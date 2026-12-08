using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace NodePerchApp {
    // JSON frames and validated client models share case-insensitive field access.
    public static class Fields {
        public static object Unwrap(object value) {
            if(value != null && value.GetType().FullName == "System.Management.Automation.PSObject") {
                object raw=value.GetType().GetProperty("BaseObject").GetValue(value,null);
                if(raw != null && raw.GetType().FullName != "System.Management.Automation.PSCustomObject") return raw;
            }
            return value;
        }
        public static object Get(object value,string name,object fallback=null) {
            value=Unwrap(value);
            // JSON frames use Dictionary<string,object>. Its typed enumerator avoids
            // boxing each entry and preserves the first case-insensitive match.
            var fields=value as Dictionary<string,object>;
            if(fields!=null) {
                foreach(var pair in fields)if(String.Equals(pair.Key,name,StringComparison.OrdinalIgnoreCase))return Unwrap(pair.Value);
                return fallback;
            }
            var dict=value as IDictionary;
            if(dict!=null){foreach(DictionaryEntry e in dict)if(String.Equals(Convert.ToString(e.Key),name,StringComparison.OrdinalIgnoreCase))return Unwrap(e.Value);return fallback;}
            if(value==null)return fallback;
            if(value.GetType().FullName=="System.Management.Automation.PSObject") {
                object properties=value.GetType().GetProperty("Properties").GetValue(value,null);
                object property=properties.GetType().GetProperty("Item",new[]{typeof(string)}).GetValue(properties,new object[]{name});
                return property==null?fallback:Unwrap(property.GetType().GetProperty("Value").GetValue(property,null));
            }
            var info=value.GetType().GetProperty(name,BindingFlags.Public|BindingFlags.Instance|BindingFlags.IgnoreCase);
            return info==null?fallback:info.GetValue(value,null);
        }
        public static string Text(object value){return Convert.ToString(Unwrap(value),CultureInfo.InvariantCulture)??"";}
        public static string GpuKey(object gpu) {
            string device=Text(Get(gpu,"device_id"));
            return device.Length>0 ? device : Text(Get(gpu,"index"));
        }
        public static object[] Items(object value){var list=Unwrap(value) as IEnumerable;return list==null||value is string?new object[0]:list.Cast<object>().ToArray();}
        public static double? Number(object value){value=Unwrap(value);return value==null||value is DBNull?(double?)null:Convert.ToDouble(value,CultureInfo.InvariantCulture);}
        public static object Object(params object[] pairs){var d=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)d[(string)pairs[i]]=pairs[i+1];return d;}
    }
    public static class HostSettings {
        const string AliasPattern = @"^[A-Za-z0-9][A-Za-z0-9_.-]*$";
        static bool Match(string value, string pattern) { return Regex.IsMatch(value ?? "", pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
        static string Profile { get { return Environment.GetEnvironmentVariable("USERPROFILE") ?? ""; } }
        public static void AssertAlias(string alias) {
            if (!Match(alias, AliasPattern)) throw new ArgumentException("SSH 别名无效，请使用字母、数字、点、下划线或短横线，并以字母或数字开头。");
        }
        public static string DisplayName(string name) {
            name = (name ?? "").Trim();
            if (name.Length == 0 || Match(name, @"[\x00-\x1f]")) throw new ArgumentException("请填写显示名称。");
            return name;
        }
        public static string[] Tokens(string text) {
            var result = new List<string>();
            var token = new StringBuilder(); char quote = '\0';
            text = text ?? "";
            for (int i = 0; i < text.Length; i++) {
                char ch = text[i];
                if (ch == '\\' && i + 1 < text.Length && (text[i + 1] == '"' || text[i + 1] == '\'' || Char.IsWhiteSpace(text[i + 1]))) { token.Append(text[++i]); continue; }
                if (quote != '\0') { if (ch == quote) quote = '\0'; else token.Append(ch); continue; }
                if (ch == '"' || ch == '\'') { quote = ch; continue; }
                if (ch == '#') break;
                if (Char.IsWhiteSpace(ch)) { if (token.Length > 0) { result.Add(token.ToString()); token.Clear(); } }
                else token.Append(ch);
            }
            if (quote == '\0' && token.Length > 0) result.Add(token.ToString());
            return result.ToArray();
        }
        sealed class Discovery {
            readonly HashSet<string> files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly HashSet<string> aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly List<HostTarget> Targets = new List<HostTarget>();
            bool inMatch;
            internal void Read(string path, int depth) {
                if (depth > 64) return;
                string absolute = Path.GetFullPath(path);
                if (!files.Add(absolute) || !File.Exists(absolute)) return;
                string[] lines;
                try { lines = File.ReadAllLines(absolute, Encoding.UTF8); }
                catch (Exception e) { throw new IOException("无法读取 SSH 配置 " + absolute + "：" + e.Message, e); }
                foreach (string line in lines) {
                    var match = Regex.Match(line, @"^\s*([^\s=#]+)\s*(?:=\s*)?(.*)$");
                    if (!match.Success) continue;
                    string keyword = match.Groups[1].Value.ToLowerInvariant();
                    string[] tokens = Tokens(match.Groups[2].Value);
                    if (keyword == "match") { inMatch = true; continue; }
                    if (keyword == "host") {
                        inMatch = false;
                        foreach (string alias in tokens) if (Match(alias, AliasPattern) && aliases.Add(alias)) Targets.Add(SshTarget(alias, alias, absolute));
                    } else if (keyword == "include" && !inMatch) {
                        foreach (string token in tokens) {
                            string include = token;
                            if (include == "~") include = Profile;
                            else if (Match(include, @"^~[/\\]")) include = Path.Combine(Profile, include.Substring(2));
                            if (!Path.IsPathRooted(include)) include = Path.Combine(Profile, ".ssh", include);
                            if (include.IndexOfAny(new[] { '*', '?', '[' }) < 0) Read(include, depth + 1);
                            else foreach (string child in ExpandInclude(include)) Read(child, depth + 1);
                        }
                    }
                }
            }
        }
        static IEnumerable<string> ExpandInclude(string pattern) {
            // .NET Framework GetFullPath rejects wildcards; normalize the directory components first.
            string marker = Guid.NewGuid().ToString("N");
            string absolute = Path.GetFullPath(pattern.Replace("*", marker + "S").Replace("?", marker + "Q"))
                .Replace(marker + "S", "*").Replace(marker + "Q", "?");
            string root = Path.GetPathRoot(absolute.Replace('*', '_').Replace('?', '_'));
            string[] parts = absolute.Substring(root.Length).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            var paths = new List<string> { root };
            for (int i = 0; i < parts.Length; i++) {
                var next = new List<string>(); bool last = i == parts.Length - 1;
                foreach (string parent in paths) {
                    try {
                        var wildcard = new Regex(GlobPattern(parts[i]),RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
                        foreach (string entry in Directory.EnumerateFileSystemEntries(parent))
                            if (wildcard.IsMatch(Path.GetFileName(entry)) && (last ? File.Exists(entry) : Directory.Exists(entry))) next.Add(entry);
                    } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                paths = next;
            }
            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }
        static string GlobPattern(string value) {
            var pattern = new StringBuilder("^");
            for (int i = 0; i < value.Length; i++) {
                char ch = value[i];
                if (ch == '*') pattern.Append(".*");
                else if (ch == '?') pattern.Append('.');
                else if (ch == '[' && value.IndexOf(']', i + 1) > i + 1) {
                    int end = value.IndexOf(']', i + 1);
                    string range = value.Substring(i + 1, end - i - 1);
                    pattern.Append('[');
                    if (range[0] == '!') { pattern.Append('^'); range = range.Substring(1); }
                    pattern.Append(range.Replace("\\", "\\\\").Replace("^", "\\^"));
                    pattern.Append(']'); i = end;
                } else pattern.Append(Regex.Escape(ch.ToString()));
            }
            return pattern.Append('$').ToString();
        }
        public static HostTarget[] Discover(string configPath) { var discovery = new Discovery(); discovery.Read(configPath, 0); return discovery.Targets.ToArray(); }
        static HostTarget SshTarget(string alias, string name, string source) {
            return new HostTarget { Id="ssh:"+alias.ToLowerInvariant(),Name=name,Kind="ssh",Alias=alias,Source=source };
        }
        public static HostTarget Manual(string name, string address, string user, object port, string identity, bool skipIdentityCheck) {
            name = DisplayName(name); address = (address ?? "").Trim(); user = user ?? ""; identity = identity ?? "";
            bool bracketed = address.StartsWith("[") && address.EndsWith("]");
            if (bracketed) address = address.Substring(1, address.Length - 2);
            IPAddress parsed;
            bool isIp = IPAddress.TryParse(address, out parsed);
            bool isDns = address.Length <= 253 && Match(address, @"^(?=.{1,253}$)[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*\.?$");
            if (bracketed || Match(address, @"^\d+(?:\.\d+){3}$")) isDns = false;
            if (bracketed && isIp && parsed.AddressFamily != AddressFamily.InterNetworkV6) isIp = false;
            if (address.Length == 0 || address.StartsWith("-") || Match(address, "[\\s\\x00-\\x1f\"'/@]") || (!isIp && !isDns))
                throw new ArgumentException("请只填主机名或 IP。");
            int number;
            if (!Int32.TryParse(Fields.Text(port), out number) || number < 1 || number > 65535) throw new ArgumentException("端口须为 1–65535。");
            if (user.Length > 0 && !Match(user, @"^[A-Za-z0-9_][A-Za-z0-9_.-]*\$?$")) throw new ArgumentException("请检查 SSH 用户名。");
            if (identity.Length > 0) {
                if (Match(identity, "[\\x00-\\x1f\"<>|?*]")) throw new ArgumentException("请选择有效的私钥文件。");
                if (Match(identity, @"^~[/\\]")) identity = Path.Combine(Profile, identity.Substring(2));
                try { identity = Path.GetFullPath(identity); if (!skipIdentityCheck && !File.Exists(identity)) throw new FileNotFoundException(); }
                catch { throw new ArgumentException("找不到私钥文件，请重新选择。"); }
            }
            return new HostTarget {Id="manual:"+Guid.NewGuid().ToString(),Name=name,Kind="manual",Address=address,User=user,Port=number,IdentityFile=identity};
        }
        public static DashboardSettings Defaults() { return new DashboardSettings(); }
        public static DashboardSettings Normalize(object settings) {
            object raw = Fields.Unwrap(settings);
            if (raw==null || (!(raw is IDictionary) && !(raw is DashboardSettings) && !raw.GetType().FullName.StartsWith("System.Management.Automation.PS"))) throw new ArgumentException("看板设置必须是配置对象。");
            if (Fields.Text(Fields.Get(settings, "Version", 1)) != "1") throw new ArgumentException("看板设置版本不受支持。");
            object theme = Fields.Get(settings, "Theme", "dark"), collapsed = Fields.Get(settings, "Collapsed", false), last = Fields.Get(settings, "LastTargetId", "");
            if (!(theme is string) || !new[] { "system", "light", "dark" }.Contains((string)theme)) throw new ArgumentException("主题设置无效，请选择 system、light 或 dark。");
            if (!(collapsed is bool)) throw new ArgumentException("主机栏折叠设置必须是布尔值。");
            if (!(last is string) || ((string)last != "" && !Match((string)last, @"^(ssh:[a-z0-9][a-z0-9_.-]*|manual:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$"))) throw new ArgumentException("上次连接的主机标识无效。");
            object input = Fields.Unwrap(Fields.Get(settings, "Targets", new object[0]));
            if (input != null && !(input is IList)) throw new ArgumentException("主机列表格式无效。");
            var targets = new List<HostTarget>(); var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object target in (IList)input ?? new object[0]) {
                if (target == null) throw new ArgumentException("主机列表包含空项。");
                string kind = Fields.Text(Fields.Get(target, "Kind", "")); HostTarget clean;
                if (String.Equals(kind, "manual", StringComparison.OrdinalIgnoreCase)) {
                    clean = Manual(Fields.Text(Fields.Get(target, "Name", "")), Fields.Text(Fields.Get(target, "Address", "")), Fields.Text(Fields.Get(target, "User", "")), Fields.Get(target, "Port", 22), Fields.Text(Fields.Get(target, "IdentityFile", "")), true);
                    string id = Fields.Text(Fields.Get(target, "Id", "")); Guid guid;
                    if (!id.StartsWith("manual:") || !Guid.TryParseExact(id.Substring(7), "D", out guid)) throw new ArgumentException("手动主机标识无效。");
                    clean.Id = id;
                } else if (String.Equals(kind, "ssh", StringComparison.OrdinalIgnoreCase)) {
                    string alias = Fields.Text(Fields.Get(target, "Alias", "")); AssertAlias(alias);
                    clean = SshTarget(alias, DisplayName(Fields.Text(Fields.Get(target, "Name", alias))), Fields.Text(Fields.Get(target, "Source", "")));
                    object overrides=Fields.Get(target,"Overrides");
                    if(overrides!=null){
                        object address=Fields.Get(overrides,"Address"),user=Fields.Get(overrides,"User"),port=Fields.Get(overrides,"Port"),identity=Fields.Get(overrides,"IdentityFile");
                        var validated=Manual(clean.Name,address==null?"localhost":Fields.Text(address),Fields.Text(user),port??22,Fields.Text(identity),true);
                        clean.Overrides=new SshOverrides{Address=address==null?null:validated.Address,User=user==null?null:validated.User,Port=port==null?(int?)null:validated.Port,IdentityFile=identity==null?null:validated.IdentityFile};
                        if(!clean.Overrides.Any)clean.Overrides=null;
                    }
                } else throw new ArgumentException("主机类型无效，只支持 SSH 别名和手动主机。");
                object enabled = Fields.Get(target, "Enabled", true);
                if (!(enabled is bool)) throw new ArgumentException("主机监控启用状态必须是布尔值。");
                clean.Enabled = (bool)enabled;
                clean.SidebarName = Fields.Text(Fields.Get(target,"SidebarName",""));
                clean.SidebarIcon = Fields.Text(Fields.Get(target,"SidebarIcon",""));
                int sampleInterval; if(!Int32.TryParse(Fields.Text(Fields.Get(target,"SampleInterval",5)),out sampleInterval)||!new[]{2,5,10}.Contains(sampleInterval))throw new ArgumentException("采样间隔须为 2、5 或 10 秒。");clean.SampleInterval=sampleInterval;
                if (!ids.Add(clean.Id)) throw new ArgumentException("主机列表包含重复标识。");
                targets.Add(clean);
            }
            return new DashboardSettings {Theme=(string)theme,Collapsed=(bool)collapsed,Targets=targets.ToArray(),LastTargetId=(string)last};
        }
        public static DashboardSettings Read(string path) {
            if (!File.Exists(path)) return Defaults();
            try {
                string json = File.ReadAllText(Path.GetFullPath(path), Encoding.UTF8);
                if (String.IsNullOrWhiteSpace(json)) throw new FormatException("文件内容为空");
                if (!json.TrimStart().StartsWith("{")) throw new FormatException("文件必须包含配置对象");
                return Normalize(new JavaScriptSerializer {MaxJsonLength=int.MaxValue}.DeserializeObject(json));
            } catch (Exception e) { throw new IOException("无法读取看板设置，原文件已保留。请检查 " + path + "。原因：" + e.Message, e); }
        }
        public static void Save(object settings, string path) {
            string temporary = null;
            try {
                DashboardSettings clean = Normalize(settings);
                string absolute = Path.GetFullPath(path), directory = Path.GetDirectoryName(absolute);
                Directory.CreateDirectory(directory);
                temporary = Path.Combine(directory, ".settings-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(temporary, new JavaScriptSerializer {MaxJsonLength=int.MaxValue}.Serialize(Fields.Object("Version",1,"Theme",clean.Theme,"Collapsed",clean.Collapsed,"LastTargetId",clean.LastTargetId,"Targets",clean.Targets.Select(t=>Fields.Object("Id",t.Id,"Name",t.Name,"Kind",t.Kind,"Alias",t.Alias,"Address",t.Address,"User",t.User,"Port",t.Port,"IdentityFile",t.IdentityFile,"Source",t.Source,"Enabled",t.Enabled,"Overrides",t.Overrides,"SampleInterval",t.SampleInterval,"SidebarName",t.SidebarName,"SidebarIcon",t.SidebarIcon)).ToArray())), new UTF8Encoding(false));
                if (File.Exists(absolute)) File.Replace(temporary, absolute, null); else File.Move(temporary, absolute);
            } catch (Exception e) { throw new IOException("无法保存看板设置：" + e.Message, e); }
            finally { if (temporary != null && File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}

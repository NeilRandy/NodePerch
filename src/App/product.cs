using System;
using System.IO;
using System.Reflection;
using System.Windows;

namespace NodePerchApp {
    public static class Product {
        public const string Author = "RandyNeil";
        public static readonly string Version = typeof(Product).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
        public const string Copyright = "Copyright © 2026 RandyNeil";
        public const string LicenseSummary = "采用 MIT License，允许使用、修改和分发，包括商业用途。软件的所有副本或实质性部分须附上版权和许可声明。";

        public static object LoadView(string name) {
            if (Path.GetFileName(name) != name || !name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("无效的界面资源名称。", "name");
            return Application.LoadComponent(new Uri("/NodePerch.Runtime;component/src/Views/" + name, UriKind.Relative));
        }

        public static string ReadLicense() {
            using (var stream = typeof(Product).Assembly.GetManifestResourceStream("NodePerch.License")) {
                if (stream == null) throw new InvalidOperationException("找不到使用许可，请重新获取完整程序。");
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }
    }
}

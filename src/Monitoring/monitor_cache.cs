using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

// One producer per connection. Published frames and summary samples are read-only.
public sealed class ResourceHistorySample {
    public DateTime At { get; private set; }
    public double Cpu { get; private set; }
    public ReadOnlyDictionary<string, double> Gpus { get; private set; }
    public ResourceHistorySample(DateTime at, double cpu, IDictionary<string, double> gpus) {
        At = at; Cpu = cpu;
        Gpus = new ReadOnlyDictionary<string, double>(new Dictionary<string, double>(gpus));
    }
}

public sealed class ResourceHostSnapshot {
    public object Frame { get; internal set; }
    public DateTime ReceivedAt { get; internal set; }
    public long Sequence { get; internal set; }
    public int Generation { get; internal set; }
    public string Status { get; internal set; }
    public string Message { get; internal set; }
    public string Platform { get; internal set; }
    public ResourceHistorySample[] Samples { get; internal set; }
}

public sealed class ResourceHostCache {
    internal readonly NodePerchApp.ProcessIconCache ProcessIcons = new NodePerchApp.ProcessIconCache();
    readonly object gate = new object();
    readonly Queue<ResourceHistorySample> samples = new Queue<ResourceHistorySample>();
    object frame;
    DateTime receivedAt = DateTime.MinValue;
    long sequence;
    int generation;
    bool needsBreak;
    string sharedId="";long sharedSequence;
    string status = "connecting", message = "", platform = "";

    void Prune(DateTime now) {
        DateTime cutoff = now.AddMinutes(-10);
        // At the supported minimum interval of 2s: 301 samples plus 300 gaps.
        while (samples.Count > 0 && (samples.Peek().At < cutoff || samples.Count > 602)) samples.Dequeue();
    }

    public void SetStatus(string value, string detail) {
        lock (gate) {
            if (value == "connecting") generation++;
            if (frame != null && value != "live") needsBreak = true;
            status = value; message = detail ?? "";
        }
    }

    public void SetPlatform(string value) {
        lock (gate) { platform = value ?? ""; }
    }

    public void Publish(object value, DateTime at, double cpu, string[] ids, double[] values, string system) {
        if (ids.Length != values.Length) throw new ArgumentException("GPU arrays differ in length.");
        var gpus = new Dictionary<string, double>();
        for (int i = 0; i < ids.Length; i++) gpus[ids[i]] = values[i];
        var sample = new ResourceHistorySample(at, cpu, gpus);
        lock (gate) {
            if (needsBreak && samples.Count > 0)
                samples.Enqueue(new ResourceHistorySample(at.AddTicks(-1), Double.NaN, new Dictionary<string, double>()));
            samples.Enqueue(sample);
            frame = value; receivedAt = at; sequence++;
            if (system == "linux" || system == "windows") platform = system;
            status = "live"; message = ""; needsBreak = false;
            Prune(at);
        }
    }

    public ResourceHostSnapshot Read(bool includeSamples, DateTime now) {
        lock (gate) {
            Prune(now);
            return new ResourceHostSnapshot {
                Frame = frame, ReceivedAt = receivedAt, Sequence = sequence,
                Generation = generation, Status = status, Message = message, Platform = platform,
                Samples = includeSamples ? samples.ToArray() : null
            };
        }
    }
    public void PublishShared(object value,string id,long remoteSequence,long[] ids,ResourceHistorySample[] history,DateTime sampledAt,string system){
        lock(gate){
            if(sharedId!=id){samples.Clear();sharedSequence=0;sharedId=id;}
            for(int i=0;i<history.Length;i++)if(ids[i]>sharedSequence)samples.Enqueue(history[i]);
            if(remoteSequence>sharedSequence){sharedSequence=remoteSequence;sequence++;}
            frame=value;receivedAt=sampledAt;platform=system;status="live";message="";needsBreak=false;Prune(DateTime.UtcNow);
        }
    }
}

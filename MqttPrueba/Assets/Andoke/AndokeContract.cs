// Unico archivo que se debe ajustar cuando Teleco entregue el contrato (TEL-04).
using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Andoke
{
    public static class Topics
    {
        public const string Root = "andoke";
        public static readonly string[] Subscriptions =
        {
            Root + "/+/status", Root + "/+/sync_progress", Root + "/+/sensor", Root + "/+/ack"
        };
        // node = "zona1".."zona5" o "all"
        public static string Command(string node) => $"{Root}/{node}/cmd";
    }

    public class Command
    {
        [JsonProperty("id")] public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        [JsonProperty("cmd")] public string Cmd;
        [JsonProperty("track")] public string Track;
        [JsonProperty("value")] public int? Value;
        [JsonProperty("mode")] public string Mode;
        [JsonProperty("files")] public List<AudioInfo> Files;
    }

    public class AudioInfo
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("name")] public string Name;
        [JsonProperty("size")] public long Size;
        [JsonProperty("crc32")] public string Crc32;
        [JsonProperty("url")] public string Url;
    }

    public class NodeStatus
    {
        [JsonProperty("online")] public bool Online;
        [JsonProperty("state")] public string State;
        [JsonProperty("track")] public string Track;
        [JsonProperty("volume")] public int Volume;
        [JsonProperty("mode")] public string Mode;
        [JsonProperty("rssi")] public int Rssi;
        [JsonProperty("files")] public List<string> Files = new List<string>();
    }

    public class SyncProgress
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("file")] public string File;
        [JsonProperty("state")] public string State;
        [JsonProperty("percent")] public int Percent;
        [JsonProperty("error")] public string Error;
    }

    public class SensorEvent
    {
        [JsonProperty("type")] public string Type;
        [JsonProperty("value")] public double Value;
    }

    public class Ack
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("ok")] public bool Ok;
        [JsonProperty("error")] public string Error;
    }
}

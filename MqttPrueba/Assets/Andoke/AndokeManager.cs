// Puente entre la red y Unity: todo lo que llega se procesa en el hilo principal.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace Andoke
{
    public class NodeView
    {
        public NodeStatus Status = new NodeStatus();
        public SyncProgress Sync;
        public float LastSeen;
    }

    public class AndokeManager : MonoBehaviour
    {
        [Header("Broker MQTT")]
        public string mqttHost = "127.0.0.1";
        public int mqttPort = 1883;
        public string mqttUser = "andoke";
        public string mqttPassword = "andoke123";
        [Header("API")]
        public string apiUrl = "http://127.0.0.1:8000";
        public string apiToken = "andoke-test-token";
        [Header("Tiempos (segundos)")]
        public float offlineAfter = 15f;
        public float ackTimeout = 5f;

        public readonly SortedDictionary<string, NodeView> Nodes = new SortedDictionary<string, NodeView>();
        public readonly List<string> LogLines = new List<string>();
        public List<AudioInfo> Audios = new List<AudioInfo>();
        public bool BrokerConnected { get; private set; }
        public string AudioFolder => Path.Combine(Application.persistentDataPath, "audios");
        public event Action Changed; // la UI definitiva se suscribe aqui

        private readonly ConcurrentQueue<Action> _main = new ConcurrentQueue<Action>();
        private readonly Dictionary<string, float> _pending = new Dictionary<string, float>();
        private AndokeMqttClient _mqtt;
        private AndokeApiClient _api;

        private void Start()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 30;
            _api = new AndokeApiClient(apiUrl, apiToken);
            _mqtt = new AndokeMqttClient();
            _mqtt.ConnectionChanged += up => _main.Enqueue(() =>
            {
                BrokerConnected = up;
                if (!up) foreach (var n in Nodes.Values) n.Status.Online = false;
                AddLog(up ? "Conectado al broker" : "Sin conexion con el broker");
            });
            _mqtt.Log += text => _main.Enqueue(() => AddLog(text));
            _mqtt.MessageReceived += (node, kind, json) => _main.Enqueue(() => Handle(node, kind, json));
            _mqtt.Start(mqttHost, mqttPort, mqttUser, mqttPassword);
            RefreshAudios();
        }

        private void Update()
        {
            while (_main.TryDequeue(out var action)) action();

            foreach (var pair in Nodes)
                if (pair.Value.Status.Online && Time.realtimeSinceStartup - pair.Value.LastSeen > offlineAfter)
                {
                    pair.Value.Status.Online = false;
                    AddLog($"{pair.Key} sin conexion (sin reporte)");
                }

            foreach (var id in _pending.Where(p => Time.realtimeSinceStartup > p.Value).Select(p => p.Key).ToList())
            {
                _pending.Remove(id);
                AddLog($"Comando {id} sin respuesta");
            }
        }

        private NodeView Node(string name)
        {
            if (!Nodes.TryGetValue(name, out var view)) Nodes[name] = view = new NodeView();
            return view;
        }

        private void Handle(string node, string kind, string json)
        {
            try
            {
                switch (kind)
                {
                    case "status":
                        var view = Node(node);
                        var was = view.Status.Online;
                        view.Status = JsonConvert.DeserializeObject<NodeStatus>(json);
                        view.LastSeen = Time.realtimeSinceStartup;
                        if (was && !view.Status.Online) AddLog($"{node} sin conexion");
                        break;
                    case "sync_progress":
                        var progress = JsonConvert.DeserializeObject<SyncProgress>(json);
                        Node(node).Sync = progress;
                        Node(node).LastSeen = Time.realtimeSinceStartup;
                        // Mientras descarga se amplia el plazo de respuesta
                        if (_pending.ContainsKey(progress.Id))
                            _pending[progress.Id] = Time.realtimeSinceStartup + 30f;
                        if (progress.State == "error") AddLog($"{node}: {progress.File}: {progress.Error}");
                        break;
                    case "sensor":
                        var sensor = JsonConvert.DeserializeObject<SensorEvent>(json);
                        AddLog($"{node}: sensor {sensor.Type} = {sensor.Value}");
                        break;
                    case "ack":
                        var ack = JsonConvert.DeserializeObject<Ack>(json);
                        _pending.Remove(ack.Id); // con "all" basta la primera respuesta
                        AddLog(ack.Ok ? $"{node}: OK ({ack.Id})" : $"{node}: ERROR {ack.Error}");
                        break;
                }
                Changed?.Invoke();
            }
            catch (Exception ex) { AddLog($"Mensaje invalido de {node}/{kind}: {ex.Message}"); }
        }

        public async void Send(string node, Command command)
        {
            _pending[command.Id] = Time.realtimeSinceStartup + ackTimeout;
            if (!await _mqtt.SendAsync(node, command))
            {
                _pending.Remove(command.Id);
                AddLog("No se envio el comando: sin broker");
            }
        }

        public void Play(string node, string track) => Send(node, new Command { Cmd = "play", Track = track });
        public void Pause(string node) => Send(node, new Command { Cmd = "pause" });
        public void Stop(string node) => Send(node, new Command { Cmd = "stop" });
        public void SetVolume(string node, int v) => Send(node, new Command { Cmd = "volume", Value = v });
        public void SetMode(string node, string mode) => Send(node, new Command { Cmd = "set_mode", Mode = mode });
        public void DeleteAudio(string node, string track) => Send(node, new Command { Cmd = "delete_audio", Track = track });
        public void Reboot(string node) => Send(node, new Command { Cmd = "reboot" });
        public void SyncSd(string node, List<AudioInfo> files) => Send(node, new Command { Cmd = "sync_sd", Files = files });

        public async void RefreshAudios()
        {
            try
            {
                Audios = await _api.SyncFolderAsync(AudioFolder);
                AddLog($"API: {Audios.Count} audios indexados");
                Changed?.Invoke();
            }
            catch (Exception ex) { AddLog("API: " + ex.Message); }
        }

        private void AddLog(string text)
        {
            LogLines.Insert(0, $"{DateTime.Now:HH:mm:ss}  {text}");
            if (LogLines.Count > 200) LogLines.RemoveAt(LogLines.Count - 1);
            Debug.Log("[Andoke] " + text);
        }

        private void OnDestroy()
        {
            _mqtt?.Dispose();
            _api?.Dispose();
        }
    }
}

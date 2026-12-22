// Cliente MQTT sin dependencias de Unity (MQTTnet 4.3.x), con reconexion automatica.
using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using Newtonsoft.Json;

namespace Andoke
{
    public class AndokeMqttClient : IDisposable
    {
        // OJO: estos eventos llegan en hilos secundarios.
        public event Action<bool> ConnectionChanged;
        public event Action<string, string, string> MessageReceived; // nodo, tipo, json
        public event Action<string> Log;

        private readonly IMqttClient _client = new MqttFactory().CreateMqttClient();
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private MqttClientOptions _options;
        private Task _loop;
        private bool _wasConnected;

        public bool IsConnected => _client.IsConnected;

        public void Start(string host, int port, string user, string password)
        {
            if (_loop != null) return;
            _options = new MqttClientOptionsBuilder()
                .WithTcpServer(host, port)
                .WithCredentials(user, password)
                .WithClientId("andoke-unity-" + Guid.NewGuid().ToString("N").Substring(0, 6))
                .WithCleanSession()
                .WithKeepAlivePeriod(TimeSpan.FromSeconds(10))
                .WithTimeout(TimeSpan.FromSeconds(5))
                .Build();

            _client.ApplicationMessageReceivedAsync += e =>
            {
                var parts = e.ApplicationMessage.Topic.Split('/');
                var segment = e.ApplicationMessage.PayloadSegment;
                if (parts.Length == 3 && segment.Array != null)
                    MessageReceived?.Invoke(parts[1], parts[2],
                        Encoding.UTF8.GetString(segment.Array, segment.Offset, segment.Count));
                return Task.CompletedTask;
            };

            _loop = Task.Run(ConnectLoop);
        }

        private async Task ConnectLoop()
        {
            var wait = 1;
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    if (!_client.IsConnected)
                    {
                        Notify(false);
                        await _client.ConnectAsync(_options, _stop.Token);
                        // Algunas respuestas de rechazo no lanzan excepcion en 4.x
                        if (!_client.IsConnected) throw new Exception("el broker rechazo la conexion");
                        foreach (var topic in Topics.Subscriptions)
                            await _client.SubscribeAsync(topic, MqttQualityOfServiceLevel.AtLeastOnce, _stop.Token);
                        Notify(true);
                        wait = 1;
                    }
                    await Task.Delay(1000, _stop.Token);
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    Log?.Invoke($"MQTT: {ex.Message} (reintento en {wait}s)");
                    try { await Task.Delay(TimeSpan.FromSeconds(wait), _stop.Token); }
                    catch (OperationCanceledException) { break; }
                    wait = Math.Min(wait * 2, 15);
                }
            }
        }

        private void Notify(bool connected)
        {
            if (connected == _wasConnected) return;
            _wasConnected = connected;
            ConnectionChanged?.Invoke(connected);
        }

        /// <summary>Publica un comando (QoS 1, sin retain). Devuelve false si no hay broker.</summary>
        public async Task<bool> SendAsync(string node, Command command)
        {
            if (!_client.IsConnected) return false;
            var json = JsonConvert.SerializeObject(command,
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
            var message = new MqttApplicationMessageBuilder()
                .WithTopic(Topics.Command(node))
                .WithPayload(json)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build();
            try { await _client.PublishAsync(message, _stop.Token); return true; }
            catch (Exception ex) { Log?.Invoke("MQTT: no se pudo publicar: " + ex.Message); return false; }
        }

        public void Dispose()
        {
            _stop.Cancel();
            try { _loop?.Wait(2000); } catch (AggregateException) { }
            _client.Dispose();
        }
    }
}

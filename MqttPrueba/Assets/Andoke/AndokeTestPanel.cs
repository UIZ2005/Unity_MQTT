// Panel provisional (IMGUI) para probar la comunicacion antes de tener la UI definitiva.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Andoke
{
    [RequireComponent(typeof(AndokeManager))]
    public class AndokeTestPanel : MonoBehaviour
    {
        private AndokeManager _m;
        private int _audio;

        private void Awake() => _m = GetComponent<AndokeManager>();

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(10, 10, Screen.width - 20, Screen.height - 20));
            GUILayout.Label($"Broker: {(_m.BrokerConnected ? "CONECTADO" : "DESCONECTADO")}    Carpeta: {_m.AudioFolder}");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Subir carpeta / refrescar", GUILayout.Width(200))) _m.RefreshAudios();
            if (GUILayout.Button("Abrir carpeta", GUILayout.Width(120))) Application.OpenURL("file://" + _m.AudioFolder);
            var names = _m.Audios.Select(a => a.Name).ToArray();
            if (names.Length > 0) _audio = GUILayout.Toolbar(Mathf.Min(_audio, names.Length - 1), names);
            GUILayout.EndHorizontal();
            var selected = names.Length > 0 ? _m.Audios[Mathf.Min(_audio, names.Length - 1)] : null;

            foreach (var pair in _m.Nodes.ToList())
            {
                var s = pair.Value.Status;
                var sync = pair.Value.Sync;
                GUILayout.BeginHorizontal("box");
                GUILayout.Label($"{pair.Key}  {(s.Online ? "en linea" : "DESCONECTADO")}  {s.State}  {s.Track}  " +
                                $"vol {s.Volume}  {s.Rssi} dBm  {s.Mode}" +
                                (sync != null ? $"  | {sync.File} {sync.State} {sync.Percent}%" : ""),
                                GUILayout.Width(560));
                if (selected != null && GUILayout.Button("Sync")) _m.SyncSd(pair.Key, new List<AudioInfo> { selected });
                if (selected != null && GUILayout.Button("Play")) _m.Play(pair.Key, selected.Name);
                if (GUILayout.Button("Pause")) _m.Pause(pair.Key);
                if (GUILayout.Button("Stop")) _m.Stop(pair.Key);
                if (GUILayout.Button("Vol -")) _m.SetVolume(pair.Key, Mathf.Max(0, s.Volume - 10));
                if (GUILayout.Button("Vol +")) _m.SetVolume(pair.Key, Mathf.Min(100, s.Volume + 10));
                if (GUILayout.Button("Auto/Man")) _m.SetMode(pair.Key, s.Mode == "auto" ? "manual" : "auto");
                if (selected != null && GUILayout.Button("Borrar")) _m.DeleteAudio(pair.Key, selected.Name);
                if (GUILayout.Button("Reboot")) _m.Reboot(pair.Key);
                GUILayout.EndHorizontal();
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("STOP en todas")) _m.Stop("all");
            if (selected != null && GUILayout.Button("Sync en todas")) _m.SyncSd("all", new List<AudioInfo> { selected });
            GUILayout.EndHorizontal();

            foreach (var line in _m.LogLines.Take(15)) GUILayout.Label(line);
            GUILayout.EndArea();
        }
    }
}

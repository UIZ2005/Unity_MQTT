// Cliente de la API REST y sincronizacion de la carpeta local de audios.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Andoke
{
    public class AndokeApiClient : IDisposable
    {
        private readonly HttpClient _http;

        public AndokeApiClient(string baseUrl, string token)
        {
            _http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(60) };
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        public async Task<List<AudioInfo>> ListAsync()
        {
            using var response = await _http.GetAsync("/api/audios");
            response.EnsureSuccessStatusCode();
            return JsonConvert.DeserializeObject<List<AudioInfo>>(await response.Content.ReadAsStringAsync());
        }

        public async Task<AudioInfo> UploadAsync(string path)
        {
            using var form = new MultipartFormDataContent();
            using var stream = File.OpenRead(path);
            form.Add(new StreamContent(stream), "file", Path.GetFileName(path));
            using var response = await _http.PostAsync("/api/audios", form);
            response.EnsureSuccessStatusCode();
            return JsonConvert.DeserializeObject<AudioInfo>(await response.Content.ReadAsStringAsync());
        }

        public async Task DeleteAsync(string id)
        {
            using var response = await _http.DeleteAsync("/api/audios/" + Uri.EscapeDataString(id));
            response.EnsureSuccessStatusCode();
        }

        /// <summary>Sube los .mp3/.wav de la carpeta que el servidor no tenga y devuelve el indice.</summary>
        public async Task<List<AudioInfo>> SyncFolderAsync(string folder)
        {
            Directory.CreateDirectory(folder);
            var remote = await ListAsync();
            var local = Directory.GetFiles(folder).Where(f =>
                f.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase));
            foreach (var path in local)
            {
                var name = Path.GetFileName(path);
                var size = new FileInfo(path).Length;
                // Provisional: compara nombre y tamano. Ajustar si la API ofrece versiones.
                if (!remote.Any(a => a.Name == name && a.Size == size))
                    await UploadAsync(path);
            }
            return await ListAsync();
        }

        public void Dispose() => _http.Dispose();
    }
}

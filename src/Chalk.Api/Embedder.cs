using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Chalk;

/// <summary>
/// OpenAI-compatible /v1/embeddings client (a gateway such as SlipSpace, or Ollama itself).
/// Vectors are Matryoshka-truncated to the board's dims and L2-normalised.
/// Config: Embeddings:BaseUrl (falls back to Embeddings:OllamaUrl), optional Embeddings:ApiKey sent as a bearer token.
/// </summary>
public sealed class Embedder(IHttpClientFactory factory, IConfiguration cfg)
{
    public const string DefaultModel = "qwen3-embedding:0.6b";

    public async Task<List<float[]>> EmbedAsync(string model, List<string> inputs, int dims, CancellationToken ct)
    {
        var url = (cfg["Embeddings:BaseUrl"] ?? cfg["Embeddings:OllamaUrl"] ?? "http://192.168.69.21:11434").TrimEnd('/');
        var http = factory.CreateClient("ollama");
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{url}/v1/embeddings")
        {
            Content = JsonContent.Create(new { model = string.IsNullOrEmpty(model) ? DefaultModel : model, input = inputs }),
        };
        if (cfg["Embeddings:ApiKey"] is { Length: > 0 } key)
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        using var resp = await http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonNode>(ct) ?? throw new InvalidOperationException("empty embed response");
        var arr = doc["data"]?.AsArray() ?? throw new InvalidOperationException("embed response has no data");
        if (arr.Count != inputs.Count) throw new InvalidOperationException($"embed response has {arr.Count} vectors for {inputs.Count} inputs");
        var result = new List<float[]>(arr.Count);
        foreach (var e in arr.OrderBy(e => e!["index"]?.GetValue<int>() ?? 0))
        {
            var v = e!["embedding"]!.AsArray().Select(x => (float)x!.GetValue<double>()).ToArray();
            if (v.Length > dims) v = v[..dims];
            if (v.Length < dims) throw new InvalidOperationException($"model returned {v.Length} dims, board needs {dims}");
            result.Add(Normalize(v));
        }
        return result;
    }

    private static float[] Normalize(float[] v)
    {
        double sum = 0;
        foreach (var x in v) sum += x * x;
        var n = Math.Sqrt(sum);
        if (n == 0) return v;
        for (var i = 0; i < v.Length; i++) v[i] = (float)(v[i] / n);
        return v;
    }

    public static string ToLiteral(float[] v) => "[" + string.Join(',', v.Select(x => x.ToString("R", CultureInfo.InvariantCulture))) + "]";
}

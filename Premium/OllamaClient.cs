using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace QuickType.Premium;

internal sealed record OllamaModel(string Name, long Size)
{
    public override string ToString()
    {
        if (Size <= 0) return Name;
        var unit = Size >= 1_000_000_000 ? "Go" : "Mo";
        var amount = Size / (unit == "Go" ? 1_000_000_000.0 : 1_000_000.0);
        return $"{Name}  ·  {amount.ToString("0.##", CultureInfo.CurrentCulture)} {unit}";
    }
}

internal sealed class OllamaException(string message) : InvalidOperationException(message);

internal sealed class OllamaClient
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        ConnectCallback = ConnectLoopbackAsync
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = 16 * 1024 * 1024
    };

    internal static bool IsLocalAddress(string address) => ParseAddress(address) is not null;

    internal Task<IReadOnlyList<OllamaModel>> ListAsync(Preferences settings, CancellationToken ct)
    {
        var server = RequireAddress(settings.Server);
        var timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        return WithTimeoutAsync(timeout, ct, token => FetchModelsAsync(server, token));
    }

    internal Task<string> GenerateAsync(Preferences settings, string system, string prompt, CancellationToken ct)
    {
        var server = RequireAddress(settings.Server);
        var model = settings.Model;
        if (string.IsNullOrWhiteSpace(model) || IsCloudName(model))
            throw new OllamaException("Sélectionnez un modèle local installé.");

        var payload = new
        {
            model,
            system,
            prompt,
            stream = false,
            think = false,
            keep_alive = settings.KeepAliveMinutes.ToString(CultureInfo.InvariantCulture) + "m",
            options = new
            {
                temperature = settings.Temperature,
                num_predict = settings.MaxTokens,
                num_ctx = settings.Context,
                top_p = settings.TopP,
                repeat_penalty = settings.RepeatPenalty
            }
        };
        return WithTimeoutAsync(TimeSpan.FromSeconds(settings.TimeoutSeconds), ct, async token =>
        {
            // Ollama can route cloud models through its local API. Recheck the
            // installed model metadata before each request containing user text.
            var models = await FetchModelsAsync(server, token).ConfigureAwait(false);
            if (!models.Any(item => item.Name.Equals(model, StringComparison.Ordinal)))
                throw new OllamaException("Le modèle sélectionné ne figure pas parmi les modèles locaux installés.");

            using var response = await Http.PostAsJsonAsync(new Uri(server, "/api/generate"), payload, token)
                .ConfigureAwait(false);
            using var json = await ReadAsync(response, token).ConfigureAwait(false);
            if (HasRemoteMetadata(json.RootElement))
                throw new OllamaException("Ollama a signalé une génération distante.");

            var answer = ReadString(json.RootElement, "response");
            if (answer.Length == 0)
                throw new OllamaException("Ollama a renvoyé une réponse vide.");
            return answer;
        });
    }

    private static async Task<IReadOnlyList<OllamaModel>> FetchModelsAsync(Uri server, CancellationToken ct)
    {
        using var response = await Http.GetAsync(new Uri(server, "/api/tags"), ct).ConfigureAwait(false);
        using var json = await ReadAsync(response, ct).ConfigureAwait(false);
        if (!json.RootElement.TryGetProperty("models", out var models))
            throw new OllamaException("La liste des modèles renvoyée par Ollama est invalide.");
        if (models.ValueKind == JsonValueKind.Null) return Array.Empty<OllamaModel>();
        if (models.ValueKind != JsonValueKind.Array)
            throw new OllamaException("La liste des modèles renvoyée par Ollama est invalide.");

        var catalog = new List<OllamaModel>();
        foreach (var entry in models.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || HasRemoteMetadata(entry)) continue;
            var name = ReadString(entry, "name");
            var model = ReadString(entry, "model");
            if (model.Length == 0) model = name;
            if (model.Length == 0 || IsCloudName(model) || IsCloudName(name)) continue;
            var size = entry.TryGetProperty("size", out var bytes) &&
                bytes.ValueKind == JsonValueKind.Number && bytes.TryGetInt64(out long count) ? count : 0;
            catalog.Add(new OllamaModel(model, size));
        }
        return catalog.DistinctBy(model => model.Name).OrderBy(model => model.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
            throw new OllamaException($"Ollama a refusé la requête (HTTP {(int)response.StatusCode}).");

        await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var json = await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
        if (json.RootElement.ValueKind == JsonValueKind.Object) return json;
        json.Dispose();
        throw new OllamaException("La réponse d’Ollama est invalide.");
    }

    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool HasRemoteMetadata(JsonElement model) =>
        ReadString(model, "remote_model").Length != 0 || ReadString(model, "remote_host").Length != 0;

    private static bool IsCloudName(string name)
    {
        var latest = name.EndsWith(":latest", StringComparison.OrdinalIgnoreCase);
        if (latest) name = name[..^":latest".Length];
        return name.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase);
    }

    private static Uri RequireAddress(string address) => ParseAddress(address) ??
        throw new OllamaException("Saisissez une adresse Ollama locale, par exemple http://127.0.0.1:11434.");

    private static Uri? ParseAddress(string address)
    {
        if (address is null || address.IndexOfAny(['@', '\\', '%', '?', '#']) >= 0 ||
            !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp || uri.Port <= 0 || !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return null;
        var host = uri.DnsSafeHost;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip)) ? uri : null;
    }

    private static async ValueTask<System.IO.Stream> ConnectLoopbackAsync(
        SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        IPAddress[] addresses;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            addresses = [IPAddress.Loopback, IPAddress.IPv6Loopback];
        else if (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip))
            addresses = [ip];
        else
            throw new OllamaException("La connexion Ollama doit rester sur cet ordinateur.");

        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException)
            {
                socket.Dispose();
                ct.ThrowIfCancellationRequested();
            }
            catch { socket.Dispose(); throw; }
        }
        throw new OllamaException("Impossible de joindre Ollama sur cet ordinateur.");
    }

    private static async Task<T> WithTimeoutAsync<T>(TimeSpan timeout, CancellationToken ct, Func<CancellationToken, Task<T>> request)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        operation.CancelAfter(timeout);
        try { return await request(operation.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new OllamaException("Le délai de réponse d’Ollama est dépassé.");
        }
        catch (HttpRequestException)
        {
            throw new OllamaException("Impossible de communiquer avec Ollama sur cet ordinateur.");
        }
        catch (JsonException)
        {
            throw new OllamaException("La réponse d’Ollama est invalide.");
        }
    }
}

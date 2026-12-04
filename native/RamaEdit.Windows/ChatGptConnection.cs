using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RamaEdit.Core;

namespace RamaEdit.Windows;

public sealed record ChatGptMessage(string Role, string Content);
public sealed record ChatGptModel(string Id, string DisplayName)
{
    public override string ToString() => DisplayName;
}
public sealed class ChatGptServiceException : InvalidOperationException
{
    public string? ErrorCode { get; }
    public string? RequestId { get; }
    public Uri? HelpUri => ErrorCode == "subscription_sharing_usage_limit_exceeded" ? new("https://chatgpt.com/settings/usage") : null;
    internal ChatGptServiceException(string message, string? errorCode, string? requestId) : base(message) { ErrorCode = errorCode; RequestId = requestId; }
}
public interface IChatGptConnection
{
    bool IsConnected { get; }
    string? AccountDisplayName { get; }
    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ChatGptModel>> GetModelsAsync(CancellationToken cancellationToken = default);
    Task<string> SendAsync(string model, IReadOnlyList<ChatGptMessage> history, Action<string>? onDelta = null, CancellationToken cancellationToken = default);
}

/// <summary>Official personal/local Sign in with ChatGPT flow; never reads another application's credentials.</summary>
public sealed class ChatGptConnection : IChatGptConnection, IDisposable
{
    const string Issuer = "https://auth.openai.com", Resource = "https://api.openai.com/v1";
    const string PlanScope = "chatgpt.tokens.use.direct";
    const int MaxJsonBytes = 1_048_576, MaxTextCharacters = 2_000_000, MaxEventCharacters = 4_000_000;
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Rama Edit.ChatGPT.Personal.v1");
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    readonly HttpClient http;
    readonly Func<Uri, CancellationToken, Task> openBrowser;
    readonly string folder, storePath;
    readonly SemaphoreSlim operations = new(1, 1);
    Store state = new(); string? activeKey;
    Discovery? discovery; DateTimeOffset discoveryUntil;
    IReadOnlyList<ChatGptModel>? models;
    int epoch; bool disposed;

    public ChatGptConnection() : this(new HttpClientHandler { AllowAutoRedirect = false }) { }
    internal ChatGptConnection(HttpMessageHandler handler, Func<Uri, CancellationToken, Task>? browserLauncher = null, string? storageDirectory = null)
    {
        http = new(handler) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RamaEdit-ChatGPT/1.0");
        openBrowser = browserLauncher ?? ((uri, _) => { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return Task.CompletedTask; });
        folder = storageDirectory ?? Path.Combine(Storage.Folder, "ChatGPT"); storePath = Path.Combine(folder, "personal-account.dat");
        state = ReadStore(); activeKey = state.ActiveKey;
    }
    Registration? Active => state.Accounts.FirstOrDefault(a => Key(a) == activeKey);
    public bool IsConnected => Active is { } a && CanInfer(a);
    public string? AccountDisplayName => Active is { } a ? (string.IsNullOrWhiteSpace(a.Email) ? "Account ChatGPT" : a.Email) : null;
    public string? CredentialLoadError { get; private set; }

    public Task ConnectAsync(CancellationToken cancellationToken = default) => ConnectCoreAsync(false, cancellationToken);
    public Task ConnectAnotherAccountAsync(CancellationToken cancellationToken = default) => ConnectCoreAsync(true, cancellationToken);

    async Task ConnectCoreAsync(bool anotherAccount, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await operations.WaitAsync(cancellationToken);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); timeout.CancelAfter(TimeSpan.FromMinutes(5));
            var token = timeout.Token;
            var config = await ConfigurationAsync(token);
            var selected = anotherAccount ? null : Active;
            string host;
            await using (var locked = await LockStoreAsync(token))
            {
                var latest = ReadStore(true);
                if (string.IsNullOrEmpty(latest.HostId)) { latest.HostId = "urn:uuid:" + Guid.NewGuid().ToString("D"); SaveStore(latest); }
                host = latest.HostId;
            }
            string verifier = RandomValue(), oauthState = RandomValue(), nonce = RandomValue();
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(4);
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string callback = $"http://127.0.0.1:{port}/auth/callback";
                var query = new Dictionary<string, string>
                {
                    ["client_id"] = selected?.ClientId ?? "dynamic_agent_client", ["ext_agent_host_id"] = host,
                    ["response_type"] = "code", ["redirect_uri"] = callback,
                    ["scope"] = "openid profile email offline_access resource.invoke " + PlanScope,
                    ["resource"] = Resource, ["state"] = oauthState, ["nonce"] = nonce,
                    ["code_challenge_method"] = "S256", ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
                };
                if (selected is null) query["agent_name_hint"] = "Rama Edit";
                else
                {
                    if (!string.IsNullOrEmpty(selected.IdToken)) query["id_token_hint"] = selected.IdToken;
                    if (!string.IsNullOrEmpty(selected.Email)) query["login_hint"] = selected.Email;
                    // This is an explicit enable action for a signed-in, plan-disabled account.
                    if (selected.AccessToken.Length > 0 && !CanInfer(selected)) query["prompt"] = "consent";
                }
                var authorization = new Uri(config.Authorize.AbsoluteUri + "?" + string.Join("&", query.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value))));
                // Starting the listener precedes browser launch. Its URI is never logged or returned to the UI.
                using var callbackLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
                var callbackTask = ReceiveCallbackAsync(listener, port, oauthState, callbackLifetime.Token);
                Dictionary<string, string> returned;
                try
                {
                    try { await openBrowser(authorization, token); }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
                    { throw new InvalidOperationException("Non è stato possibile aprire la pagina ufficiale di accesso. Controlla il browser predefinito e riprova."); }
                    returned = await callbackTask;
                }
                finally
                {
                    callbackLifetime.Cancel();
                    try { await callbackTask; } catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
                }
                if (returned.TryGetValue("error", out var error)) throw new InvalidOperationException(error == "access_denied" ? "Accesso o uso del piano ChatGPT non autorizzato. Puoi riprovare con Accedi con ChatGPT." : "Accesso ChatGPT non completato. Riprova dalla pagina ufficiale.");
                if (!returned.TryGetValue("code", out string? code) || string.IsNullOrWhiteSpace(code) || code.Length > 8192) throw new InvalidOperationException("La pagina di accesso non ha restituito un codice valido.");
                string? issued = returned.GetValueOrDefault("client_id") ?? selected?.ClientId;
                if (!ValidClient(issued) || selected is not null && issued != selected.ClientId) throw new InvalidOperationException("Registrazione ChatGPT incompleta o diversa dall'account scelto. Riprova l'accesso.");
                using var request = new HttpRequestMessage(HttpMethod.Post, config.Token) { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["client_id"] = issued!, ["code"] = code, ["code_verifier"] = verifier, ["redirect_uri"] = callback, ["resource"] = Resource }) };
                var body = await RequestJsonAsync(request, token);
                var identity = await ValidateIdentityAsync(Required(body, "id_token"), issued!, nonce, config, token);
                if (selected is not null && identity.Subject != selected.Subject) throw new InvalidOperationException("L'accesso appartiene a un altro account. La connessione precedente è stata conservata.");
                var account = ReadTokens(body, issued!, identity, null);
                await using (var locked = await LockStoreAsync(token))
                {
                    var latest = ReadStore(true); latest.HostId = host;
                    latest.Accounts.RemoveAll(a => Key(a) == Key(account)); latest.Accounts.Add(account); latest.ActiveKey = Key(account);
                    SaveStore(latest); state = latest; activeKey = latest.ActiveKey; models = null; epoch++;
                }
                if (!CanInfer(account)) throw new InvalidOperationException("Account ChatGPT collegato, ma l'uso del piano non è stato autorizzato. Premi Accedi con ChatGPT per abilitarlo usando lo stesso account.");
            }
            finally { listener.Stop(); }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new InvalidOperationException("Tempo di accesso scaduto. Premi Accedi con ChatGPT per riprovare."); }
        catch (HttpRequestException) { throw new InvalidOperationException("Impossibile raggiungere il servizio ufficiale ChatGPT. Controlla la connessione e riprova."); }
        finally { operations.Release(); }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await operations.WaitAsync(cancellationToken);
        try
        {
            epoch++; models = null; string? selectedKey = activeKey; bool confirmed = false;
            await using var locked = await LockStoreAsync(cancellationToken);
            var latest = ReadStore(true); var account = latest.Accounts.FirstOrDefault(a => Key(a) == selectedKey);
            if (account is not null && !string.IsNullOrEmpty(account.RefreshToken))
            {
                try
                {
                    var config = await ConfigurationAsync(cancellationToken);
                    if (config.Revoke is not null)
                        for (int attempt = 0; attempt < 2; attempt++)
                        {
                            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); deadline.CancelAfter(TimeSpan.FromSeconds(8));
                            using var request = new HttpRequestMessage(HttpMethod.Post, config.Revoke) { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = account.RefreshToken, ["token_type_hint"] = "refresh_token", ["client_id"] = account.ClientId }) };
                            try
                            {
                                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                                if (response.StatusCode == HttpStatusCode.OK) { confirmed = true; break; }
                                if ((int)response.StatusCode < 500) break;
                            }
                            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
                            if (attempt == 0) await Task.Delay(250, cancellationToken);
                        }
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException) { }
            }
            else confirmed = true;
            if (account is not null) { account.AccessToken = account.RefreshToken = account.IdToken = ""; account.Scopes = []; }
            SaveStore(latest); state = latest;
            if (!confirmed) throw new InvalidOperationException("Disconnessione locale completata. Non è stato possibile confermare la revoca online: puoi scollegare Rama Edit nelle impostazioni di ChatGPT.");
        }
        finally { operations.Release(); }
    }

    public async Task<IReadOnlyList<ChatGptModel>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var (access, generation) = await AccessAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, Resource + "/models"); request.Headers.Authorization = new("Bearer", access);
            var body = await RequestJsonAsync(request, cancellationToken);
            if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("models", out var catalog) || catalog.ValueKind != JsonValueKind.Array) throw new InvalidOperationException("ChatGPT non ha restituito l'elenco dei modelli disponibili.");
            var available = new List<ChatGptModel>(); var seen = new HashSet<string>();
            foreach (var item in catalog.EnumerateArray())
            {
                if (Text(item, "visibility") != "list") continue;
                string id = Required(item, "slug"), label = Text(item, "display_name") ?? id;
                if (id.Length > 256 || id.Any(char.IsControl) || label.Length > 256 || label.Any(char.IsControl)) continue;
                if (seen.Add(id)) available.Add(new(id, label));
            }
            if (generation != epoch) throw new OperationCanceledException("Connessione cambiata.");
            models = available.AsReadOnly(); return models;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new InvalidOperationException("Impossibile aggiornare i modelli ChatGPT. Riprova tra poco."); }
        catch (HttpRequestException) { throw new InvalidOperationException("Impossibile caricare i modelli ChatGPT. Controlla Internet e riprova."); }
    }

    public async Task<string> SendAsync(string model, IReadOnlyList<ChatGptMessage> history, Action<string>? onDelta = null, CancellationToken cancellationToken = default)
    {
        if (history is null || history.Count is < 1 or > 100 || history.Any(m => m is null || m.Role is not ("developer" or "user" or "assistant") || m.Content is null) || history.Sum(m => (long)m.Content.Length) > 2_000_000) throw new ArgumentException("Conversazione troppo grande o non valida. Inizia una nuova chat oppure seleziona meno testo.");
        int catalogEpoch = epoch;
        var choices = models ?? await GetModelsAsync(cancellationToken);
        if (!choices.Any(m => m.Id == model)) throw new InvalidOperationException("Scegli un modello disponibile per il tuo account ChatGPT.");
        var (access, generation) = await AccessAsync(cancellationToken);
        if (catalogEpoch != generation) throw new InvalidOperationException("Connessione ChatGPT cambiata. Aggiorna i modelli e riprova la richiesta.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); deadline.CancelAfter(TimeSpan.FromMinutes(10));
        using var request = new HttpRequestMessage(HttpMethod.Post, Resource + "/responses");
        request.Headers.Authorization = new("Bearer", access); request.Headers.Accept.Add(new("text/event-stream"));
        request.Content = new StringContent(JsonSerializer.Serialize(new { model, input = history.Select(m => new { role = m.Role, content = m.Content }).ToArray(), store = false, stream = true }), Encoding.UTF8, "application/json");
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            await EnsureSuccessAsync(response, deadline.Token);
            if (response.Content.Headers.ContentType?.MediaType != "text/event-stream") throw new InvalidOperationException("ChatGPT ha restituito una risposta non riconosciuta. Nessuna modifica applicata.");
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            string answer = await ReadResponseAsync(stream, delta => { if (generation != epoch) throw new OperationCanceledException("Connessione cambiata."); onDelta?.Invoke(delta); }, deadline.Token, RequestId(response));
            if (generation != epoch) throw new OperationCanceledException("Connessione cambiata.");
            return answer;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && generation == epoch) { throw new InvalidOperationException("Tempo di risposta ChatGPT scaduto. Nessuna modifica applicata."); }
        catch (HttpRequestException) { throw new InvalidOperationException("Collegamento ChatGPT interrotto. Nessuna modifica applicata; puoi riprovare."); }
        catch (IOException) { throw new InvalidOperationException("Collegamento ChatGPT interrotto. Nessuna modifica applicata; puoi riprovare."); }
    }

    async Task<(string Token, int Epoch)> AccessAsync(CancellationToken cancellationToken)
    {
        await operations.WaitAsync(cancellationToken);
        try
        {
            await using var locked = await LockStoreAsync(cancellationToken);
            var latest = ReadStore(true); var account = latest.Accounts.FirstOrDefault(a => Key(a) == activeKey);
            if (account is null || !CanInfer(account)) throw new InvalidOperationException("Premi Accedi con ChatGPT e autorizza Rama Edit a usare il tuo piano.");
            if (account.ExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(90) && account.EarliestRefreshAt <= DateTimeOffset.UtcNow)
            {
                var config = await ConfigurationAsync(cancellationToken);
                using var request = new HttpRequestMessage(HttpMethod.Post, config.Token) { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["client_id"] = account.ClientId, ["refresh_token"] = account.RefreshToken, ["resource"] = Resource }) };
                JsonElement body;
                try { body = await RequestJsonAsync(request, cancellationToken); }
                catch (ChatGptServiceException ex) when (ex.ErrorCode is "invalid_grant" or "invalid_refresh_token" or "token_expired" or "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused")
                {
                    account.AccessToken = account.RefreshToken = account.IdToken = ""; account.Scopes = [];
                    SaveStore(latest); state = latest; models = null; epoch++;
                    throw new ChatGptServiceException("La connessione ChatGPT non è più valida. Premi Accedi con ChatGPT per ricollegare lo stesso account.", ex.ErrorCode, ex.RequestId);
                }
                Identity identity = new(account.Subject, account.Email);
                if (Text(body, "id_token") is { Length: > 0 } freshIdentity)
                {
                    identity = await ValidateIdentityAsync(freshIdentity, account.ClientId, null, config, cancellationToken);
                    if (identity.Subject != account.Subject) throw new InvalidOperationException("Identità ChatGPT cambiata durante il rinnovo. Ricollega il tuo account.");
                }
                var updated = ReadTokens(body, account.ClientId, identity, account);
                latest.Accounts[latest.Accounts.IndexOf(account)] = updated; SaveStore(latest); account = updated;
            }
            state = latest;
            if (!CanInfer(account)) { models = null; throw new InvalidOperationException("L'uso del piano ChatGPT non è autorizzato. Premi Accedi con ChatGPT per abilitarlo sullo stesso account."); }
            if (account.ExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(5)) throw new InvalidOperationException("La connessione ChatGPT è scaduta. Riprova l'accesso.");
            return (account.AccessToken, epoch);
        }
        catch (HttpRequestException) { throw new InvalidOperationException("Impossibile rinnovare la connessione ChatGPT. Controlla Internet oppure ripeti l'accesso."); }
        finally { operations.Release(); }
    }

    async Task<Discovery> ConfigurationAsync(CancellationToken cancellationToken)
    {
        if (discovery is not null && discoveryUntil > DateTimeOffset.UtcNow) return discovery;
        using var request = new HttpRequestMessage(HttpMethod.Get, Issuer + "/.well-known/openid-configuration");
        var body = await RequestJsonAsync(request, cancellationToken);
        if (Text(body, "issuer") != Issuer) throw new InvalidOperationException("Configurazione di accesso ChatGPT non valida.");
        discovery = new(TrustedEndpoint(Required(body, "authorization_endpoint")), TrustedEndpoint(Required(body, "token_endpoint")), TrustedEndpoint(Required(body, "jwks_uri")), Text(body, "revocation_endpoint") is { } revoke ? TrustedEndpoint(revoke) : null);
        discoveryUntil = DateTimeOffset.UtcNow.AddMinutes(20); return discovery;
    }
    static Uri TrustedEndpoint(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "auth.openai.com" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0) throw new InvalidOperationException("Indirizzo di accesso ChatGPT non riconosciuto.");
        return uri;
    }
    async Task<JsonElement> RequestJsonAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); deadline.CancelAfter(TimeSpan.FromSeconds(30));
        request.Headers.Accept.Add(new("application/json"));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token); await EnsureSuccessAsync(response, deadline.Token);
        await response.Content.LoadIntoBufferAsync(MaxJsonBytes, deadline.Token);
        try { using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(deadline.Token)); return body.RootElement.Clone(); }
        catch (JsonException) { throw new InvalidOperationException("Risposta del servizio ChatGPT non riconosciuta."); }
    }
    static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var code = response.StatusCode;
        if ((int)code is >= 200 and <= 299) return;
        string? errorCode = null;
        try
        {
            await response.Content.LoadIntoBufferAsync(MaxJsonBytes, cancellationToken);
            using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
            if (body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty("error", out var error)) errorCode = SupportValue(error.ValueKind == JsonValueKind.String ? error.GetString() : Text(error, "code"));
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or IOException) { }
        string message = errorCode switch
        {
            "subscription_sharing_usage_limit_exceeded" => "Limite di utilizzo del piano ChatGPT raggiunto. Controlla l'utilizzo del tuo account e riprova più tardi.",
            "subscription_sharing_usage_unavailable" => "L'uso del piano ChatGPT è temporaneamente indisponibile. Riprova più tardi; il collegamento è stato conservato.",
            _ => code switch
        {
            HttpStatusCode.Unauthorized => "Accesso ChatGPT scaduto o revocato. Ricollega il tuo account.",
            HttpStatusCode.Forbidden => "Questo account non ha autorizzato l'uso del piano in Rama Edit oppure la funzione non è disponibile. Controlla i permessi in ChatGPT.",
            HttpStatusCode.TooManyRequests => "Limite di utilizzo ChatGPT raggiunto. Controlla l'utilizzo del tuo account e riprova più tardi.",
            _ when (int)code >= 500 => "Servizio ChatGPT temporaneamente non disponibile. Riprova più tardi.",
            _ => $"Richiesta ChatGPT non accettata (HTTP {(int)code}). Nessuna modifica applicata."
        }};
        throw new ChatGptServiceException(message, errorCode, RequestId(response));
    }
    static string? SupportValue(string? value) => value is { Length: > 0 and <= 128 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ? value : null;
    static string? RequestId(HttpResponseMessage response) => response.Headers.TryGetValues("x-request-id", out var values) ? SupportValue(values.FirstOrDefault()) : null;

    async Task<Identity> ValidateIdentityAsync(string jwt, string client, string? nonce, Discovery config, CancellationToken cancellationToken)
    {
        if (jwt.Length > 32768) throw new InvalidOperationException("Identità ChatGPT non valida.");
        string[] pieces = jwt.Split('.'); if (pieces.Length != 3) throw new InvalidOperationException("Identità ChatGPT non valida.");
        try
        {
            using var head = JsonDocument.Parse(Decode(pieces[0])); using var claims = JsonDocument.Parse(Decode(pieces[1]));
            if (Text(head.RootElement, "alg") != "RS256" || Text(head.RootElement, "kid") is not { Length: > 0 } kid || head.RootElement.TryGetProperty("crit", out _)) throw new InvalidOperationException("Firma dell'identità ChatGPT non riconosciuta.");
            using var request = new HttpRequestMessage(HttpMethod.Get, config.Jwks); var jwks = await RequestJsonAsync(request, cancellationToken);
            if (!jwks.TryGetProperty("keys", out var keys) || keys.ValueKind != JsonValueKind.Array) throw new InvalidOperationException("Chiavi di verifica ChatGPT non disponibili.");
            var matches = keys.EnumerateArray().Where(k => Text(k, "kid") == kid && Text(k, "kty") == "RSA" && (Text(k, "use") is null or "sig") && (Text(k, "alg") is null or "RS256")).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Chiave di firma ChatGPT non riconosciuta.");
            var modulus = Decode(Required(matches[0], "n")); var exponent = Decode(Required(matches[0], "e"));
            if (modulus.Length < 256 || modulus.Length > 1024 || exponent.Length is < 1 or > 8) throw new InvalidOperationException("Chiave di firma ChatGPT non valida.");
            using var rsa = RSA.Create(); rsa.ImportParameters(new() { Modulus = modulus, Exponent = exponent });
            if (!rsa.VerifyData(Encoding.ASCII.GetBytes(pieces[0] + "." + pieces[1]), Decode(pieces[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw new InvalidOperationException("Firma dell'identità ChatGPT non valida.");
            var c = claims.RootElement; long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            bool audience = c.TryGetProperty("aud", out var aud) && (aud.ValueKind == JsonValueKind.String ? aud.GetString() == client : aud.ValueKind == JsonValueKind.Array && aud.EnumerateArray().Any(a => a.ValueKind == JsonValueKind.String && a.GetString() == client));
            if (Text(c, "iss") != Issuer || !audience || !Number(c, "exp", out long exp) || !Number(c, "iat", out long iat) || exp <= now - 5 || iat > now + 5 || exp <= iat || c.TryGetProperty("nbf", out _) && (!Number(c, "nbf", out long nbf) || nbf > now + 5) || aud.ValueKind == JsonValueKind.Array && aud.GetArrayLength() > 1 && Text(c, "azp") != client || Text(c, "azp") is { } party && party != client) throw new InvalidOperationException("Identità ChatGPT scaduta o destinata a un'altra applicazione.");
            if (nonce is not null && !Same(nonce, Text(c, "nonce") ?? "")) throw new InvalidOperationException("Verifica dell'accesso ChatGPT non riuscita. Riprova.");
            string subject = Required(c, "sub"); if (subject.Length > 256 || subject.Any(char.IsControl)) throw new InvalidOperationException("Identità ChatGPT non valida.");
            string? email = Text(c, "email"); if (email is { Length: > 256 } || email?.Any(char.IsControl) == true) email = null;
            return new(subject, email);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException or ArgumentException) { throw new InvalidOperationException("Verifica dell'identità ChatGPT non riuscita. Nessuna credenziale è stata sostituita."); }
    }
    static Registration ReadTokens(JsonElement body, string client, Identity identity, Registration? old)
    {
        string access = Required(body, "access_token"), refresh = Required(body, "refresh_token"), type = Required(body, "token_type");
        string[] scopes = Text(body, "scope") is { } granted ? granted.Split(' ', StringSplitOptions.RemoveEmptyEntries) : old?.Scopes ?? [];
        if (!type.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || !Number(body, "expires_in", out long seconds) || seconds is < 1 or > 86400 || access.Length > 32768 || refresh.Length > 32768 || access.Any(char.IsControl) || refresh.Any(char.IsControl) || scopes.Length > 64 || scopes.Any(s => s.Length > 256 || s.Any(char.IsControl))) throw new InvalidOperationException("Risposta di accesso ChatGPT non riconosciuta. Ripeti l'accesso dalla pagina ufficiale.");
        DateTimeOffset earliest = DateTimeOffset.MinValue;
        if (Number(body, "earliest_refresh_at", out long unix) && unix > 0 && unix < 253402300799) earliest = DateTimeOffset.FromUnixTimeSeconds(unix);
        else if (Text(body, "earliest_refresh_at") is { } date && DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)) earliest = parsed;
        return new() { ClientId = client, Subject = identity.Subject, Email = identity.Email ?? old?.Email, AccessToken = access, RefreshToken = refresh, IdToken = Text(body, "id_token") ?? old?.IdToken ?? "", Scopes = scopes, ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(seconds), EarliestRefreshAt = earliest };
    }

    internal static async Task<string> ReadResponseAsync(Stream stream, Action<string>? onDelta, CancellationToken cancellationToken, string? requestId = null)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false, 4096, true);
        var line = new StringBuilder(); var data = new StringBuilder(); var answer = new StringBuilder(); bool complete = false;
        void Event()
        {
            if (data.Length == 0) return; string json = data.ToString(); data.Clear(); if (json == "[DONE]") return;
            using var doc = JsonDocument.Parse(json); var item = doc.RootElement; string? kind = Text(item, "type");
            if (kind == "response.output_text.delta")
            {
                string delta = Required(item, "delta"); if (delta.Length > MaxTextCharacters - answer.Length) throw new InvalidOperationException("Risposta ChatGPT troppo lunga. Chiedi una modifica più limitata.");
                answer.Append(delta); onDelta?.Invoke(delta);
            }
            else if (kind is "response.failed" or "response.incomplete" or "error")
            {
                string? code = Text(item, "code");
                if (item.TryGetProperty("response", out var failed) && failed.ValueKind == JsonValueKind.Object && failed.TryGetProperty("error", out var error)) code ??= Text(error, "code");
                throw new ChatGptServiceException(code switch
                {
                    "subscription_sharing_usage_limit_exceeded" => "Limite di utilizzo del piano ChatGPT raggiunto. Controlla l'utilizzo del tuo account e riprova più tardi. Nessuna modifica applicata.",
                    "subscription_sharing_usage_unavailable" => "L'uso del piano ChatGPT è temporaneamente indisponibile. Riprova più tardi; il collegamento è stato conservato. Nessuna modifica applicata.",
                    _ => "ChatGPT non ha completato la risposta. Nessuna modifica applicata."
                }, SupportValue(code), SupportValue(requestId));
            }
            else if (kind == "response.completed")
            {
                if (!item.TryGetProperty("response", out var response) || Text(response, "status") != "completed") throw new InvalidOperationException("Risposta ChatGPT incompleta. Nessuna modifica applicata.");
                complete = true;
            }
        }
        void Line()
        {
            string value = line.ToString().TrimEnd('\r'); line.Clear();
            if (value.Length == 0) Event();
            else if (value.StartsWith("data:", StringComparison.Ordinal))
            {
                string piece = value[5..]; if (piece.StartsWith(' ')) piece = piece[1..];
                if (piece.Length + data.Length > MaxEventCharacters) throw new InvalidOperationException("Risposta ChatGPT troppo lunga o non riconosciuta.");
                if (data.Length > 0) data.Append('\n'); data.Append(piece);
            }
        }
        try
        {
            var buffer = new char[4096]; int count;
            while (!complete && (count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    if (buffer[i] == '\n') { Line(); if (complete) break; }
                    else { if (line.Length >= MaxEventCharacters) throw new InvalidOperationException("Risposta ChatGPT troppo lunga o non riconosciuta."); line.Append(buffer[i]); }
                }
                if (complete) break;
            }
            if (!complete) { if (line.Length > 0) Line(); if (data.Length > 0) Event(); }
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException) { throw new InvalidOperationException("Risposta ChatGPT non leggibile. Nessuna modifica applicata."); }
        if (!complete || answer.Length == 0) throw new InvalidOperationException("Risposta ChatGPT interrotta o vuota. Nessuna modifica applicata.");
        return answer.ToString();
    }

    static async Task<Dictionary<string, string>> ReceiveCallbackAsync(TcpListener listener, int port, string expectedState, CancellationToken cancellationToken)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(cancellationToken);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken); deadline.CancelAfter(TimeSpan.FromSeconds(5));
            await using var stream = client.GetStream(); var header = new List<byte>(); var one = new byte[512];
            try
            {
                while (header.Count < 16384)
                {
                    int count = await stream.ReadAsync(one, deadline.Token); if (count == 0) break; header.AddRange(one.AsSpan(0, count).ToArray());
                    if (Encoding.ASCII.GetString(header.ToArray()).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }
                string[] lines = Encoding.ASCII.GetString(header.ToArray()).Split("\r\n");
                var request = lines[0].Split(' '); bool validHost = lines.Count(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) == 1 && lines.Any(l => l.Equals($"Host: 127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase));
                Dictionary<string, string>? query = null;
                if (header.Count < 16384 && validHost && request.Length == 3 && request[0] == "GET" && Uri.TryCreate("http://127.0.0.1:" + port + request[1], UriKind.Absolute, out var url) && url.AbsolutePath == "/auth/callback")
                {
                    query = []; foreach (string pair in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var split = pair.Split('=', 2); if (!query.TryAdd(WebUtility.UrlDecode(split[0]), WebUtility.UrlDecode(split.Length == 2 ? split[1] : ""))) { query = null; break; }
                    }
                }
                bool accepted = query is not null && query.TryGetValue("state", out var returnedState) && Same(expectedState, returnedState);
                string html = accepted ? "<!doctype html><meta charset=utf-8><title>Rama Edit</title><p>Puoi tornare a Rama Edit per completare il collegamento.</p>" : "<!doctype html><meta charset=utf-8><title>Rama Edit</title><p>Richiesta non valida. Torna alla pagina ufficiale di accesso ChatGPT.</p>";
                byte[] body = Encoding.UTF8.GetBytes(html); string status = accepted ? "200 OK" : "400 Bad Request";
                byte[] start = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; frame-ancestors 'none'\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(start, deadline.Token); await stream.WriteAsync(body, deadline.Token);
                if (accepted) return query!;
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or UriFormatException) { cancellationToken.ThrowIfCancellationRequested(); }
        }
    }

    Store ReadStore(bool strict = false)
    {
        if (!File.Exists(storePath)) return new();
        try
        {
            byte[] encrypted = File.ReadAllBytes(storePath); if (encrypted.Length > 4_194_304) throw new CryptographicException();
            byte[] clear = Protect(encrypted, false);
            try
            {
                var loaded = JsonSerializer.Deserialize<Store>(clear, Json) ?? throw new JsonException();
                if (loaded.Accounts is null || loaded.Accounts.Count > 64 || loaded.HostId is null || loaded.HostId.Length > 256 || loaded.HostId.Any(char.IsControl) || loaded.ActiveKey is { Length: > 520 } || loaded.Accounts.Any(a => a is null || !ValidClient(a.ClientId) || string.IsNullOrWhiteSpace(a.Subject) || a.Subject.Length > 256 || a.Subject.Any(char.IsControl) || a.AccessToken is null || a.RefreshToken is null || a.IdToken is null || a.AccessToken.Length > 32768 || a.RefreshToken.Length > 32768 || a.IdToken.Length > 32768 || a.Scopes is null || a.Scopes.Length > 64 || a.Scopes.Any(s => s is null || s.Length > 256 || s.Any(char.IsControl)) || a.Email is { Length: > 256 })) throw new JsonException();
                return loaded;
            }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            CredentialLoadError = "Non è stato possibile leggere il collegamento ChatGPT protetto di questo utente Windows.";
            if (strict) throw new InvalidOperationException(CredentialLoadError);
            return new();
        }
    }
    void SaveStore(Store value)
    {
        Directory.CreateDirectory(folder); byte[] clear = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        try
        {
            byte[] encrypted = Protect(clear, true); string temp = storePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) { file.Write(encrypted); file.Flush(true); } File.Move(temp, storePath, true); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
    async Task<FileStream> LockStoreAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return new FileStream(Path.Combine(folder, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { await Task.Delay(100, cancellationToken); }
        }
    }

    static byte[] Protect(byte[] bytes, bool encrypt)
    {
        if (!OperatingSystem.IsWindows()) throw new CryptographicException("Protezione credenziali disponibile solo su Windows.");
        var input = Blob.From(bytes); var entropy = Blob.From(Entropy); Blob output = default;
        try
        {
            bool ok = encrypt ? CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero, 1, out output) : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new CryptographicException("Protezione delle credenziali Windows non riuscita.");
            var result = new byte[output.Size]; Marshal.Copy(output.Data, result, 0, result.Length); return result;
        }
        finally { input.Clear(); entropy.Clear(); if (output.Data != IntPtr.Zero) { for (int i = 0; i < output.Size; i++) Marshal.WriteByte(output.Data, i, 0); LocalFree(output.Data); } }
    }
    [StructLayout(LayoutKind.Sequential)] struct Blob
    {
        public int Size; public IntPtr Data;
        public static Blob From(byte[] value) { var b = new Blob { Size = value.Length, Data = Marshal.AllocHGlobal(value.Length) }; Marshal.Copy(value, 0, b.Data, value.Length); return b; }
        public void Clear() { if (Data == IntPtr.Zero) return; for (int i = 0; i < Size; i++) Marshal.WriteByte(Data, i, 0); Marshal.FreeHGlobal(Data); Data = IntPtr.Zero; }
    }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool CryptProtectData(ref Blob input, string? description, ref Blob entropy, IntPtr reserved, IntPtr prompt, uint flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool CryptUnprotectData(ref Blob input, IntPtr description, ref Blob entropy, IntPtr reserved, IntPtr prompt, uint flags, out Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
    static string Key(Registration a) => a.ClientId + "|" + a.Subject;
    static bool CanInfer(Registration a) => a.AccessToken.Length > 0 && a.RefreshToken.Length > 0 && a.Scopes.Contains(PlanScope) && a.Scopes.Contains("resource.invoke");
    static string? Text(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    static string Required(JsonElement e, string key) => Text(e, key) is { Length: > 0 } value ? value : throw new InvalidOperationException("Risposta ChatGPT incompleta o non riconosciuta.");
    static bool Number(JsonElement e, string key, out long value) { value = 0; return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt64(out value); }
    static bool ValidClient(string? value) => value is { Length: >= 3 and <= 256 } && value != "dynamic_agent_client" && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
    static string RandomValue() => Base64Url(RandomNumberGenerator.GetBytes(32));
    static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static byte[] Decode(string value) { if (value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))) throw new FormatException(); string text = value.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '=')); }
    static bool Same(string a, string b) => a.Length == b.Length && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    sealed record Identity(string Subject, string? Email);
    sealed record Discovery(Uri Authorize, Uri Token, Uri Jwks, Uri? Revoke);
    sealed class Store { public string HostId { get; set; } = ""; public string? ActiveKey { get; set; } public List<Registration> Accounts { get; set; } = []; }
    sealed class Registration
    {
        public string ClientId { get; set; } = ""; public string Subject { get; set; } = ""; public string? Email { get; set; }
        public string AccessToken { get; set; } = ""; public string RefreshToken { get; set; } = ""; public string IdToken { get; set; } = ""; public string[] Scopes { get; set; } = [];
        public DateTimeOffset ExpiresAt { get; set; } public DateTimeOffset EarliestRefreshAt { get; set; }
    }
    public void Dispose() { if (disposed) return; disposed = true; epoch++; http.Dispose(); operations.Dispose(); }
}

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RamaEdit.Windows;

static class Program
{
    static int checks;
    static void Check(bool value, string name) { if (!value) throw new Exception("FAILED: " + name); checks++; Console.WriteLine("PASS: " + name); }
    static async Task Reject(Func<Task> work, string name) { try { await work(); } catch (InvalidOperationException) { Check(true, name); return; } throw new Exception("FAILED: " + name); }
    static async Task Main()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var handler = new Fake();
            using var connection = new ChatGptConnection(handler, handler.Browser, folder);
            Check(!connection.IsConnected && handler.Calls == 0, "constructing connection makes no requests");
            await connection.ConnectAsync();
            Check(connection.IsConnected && connection.AccountDisplayName == "synthetic@example.test", "signed synthetic OAuth login");
            Check(handler.RejectedState && handler.PkceValid && handler.SawDynamicClient, "loopback rejects wrong state and validates PKCE dynamic registration");
            Check(handler.Host.StartsWith("urn:uuid:"), "stable agent host assigned");
            byte[] encrypted = File.ReadAllBytes(Path.Combine(folder, "personal-account.dat"));
            string bytes = Encoding.UTF8.GetString(encrypted);
            Check(!bytes.Contains("synthetic") && !bytes.Contains("fixture-access") && !bytes.Contains("fixture-refresh"), "account credentials encrypted by Windows DPAPI");
            var catalog = await connection.GetModelsAsync();
            Check(catalog.Count == 2 && catalog[0].Id == "fixture-model" && catalog[0].DisplayName == "Fixture Model" && catalog[1].Id == "second-model", "account models preserve visible server order");
            Check(handler.Refreshes == 1 && handler.RefreshResource && handler.RefreshClient, "expiring tokens refreshed using saved client registration");
            var deltas = new StringBuilder();
            string answer = await connection.SendAsync(catalog[0].Id, [new("developer", "synthetic instruction"), new("user", "context only"), new("assistant", "prior reply"), new("user", "new request")], s => deltas.Append(s));
            Check(answer == "modifica più chiara" && deltas.ToString() == answer, "complete SSE streamed and aggregated");
            using (var payload = JsonDocument.Parse(handler.LastRequest!))
            {
                var root = payload.RootElement;
                Check(root.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(new[] { "input", "model", "store", "stream" }), "no unsupported SIWC request properties");
                Check(!root.GetProperty("store").GetBoolean() && root.GetProperty("stream").GetBoolean() && root.GetProperty("input").GetArrayLength() == 4 && root.GetProperty("input")[0].GetProperty("role").GetString() == "developer", "explicit client history, developer instruction and store false");
            }
            using (var restored = new ChatGptConnection(new Fake(), (_, _) => throw new Exception("Must not open browser"), folder))
                Check(restored.IsConnected && restored.AccountDisplayName == "synthetic@example.test", "encrypted account restored without networking");
            foreach (string bad in new[] { "nonce", "issuer", "audience", "signature", "subject", "expired" })
            {
                byte[] original = File.ReadAllBytes(Path.Combine(folder, "personal-account.dat")); handler.BadIdentity = bad;
                await Reject(() => connection.ConnectAsync(), "reject JWT " + bad);
                Check(connection.IsConnected && File.ReadAllBytes(Path.Combine(folder, "personal-account.dat")).SequenceEqual(original), "failed " + bad + " login preserves existing account");
            }
            handler.BadIdentity = "";
            await connection.ConnectAsync();
            Check(handler.ReusedRegistration && handler.StableHost, "reauthentication reuses registration and host");
            await Reject(() => connection.SendAsync("unavailable-model", [new("user", "request")]), "reject guessed model");
            foreach (string sample in new[]
            {
                "data: {\"type\":\"response.output_text.delta\",\"delta\":\"partial\"}\n\n",
                "data: [DONE]\n\n",
                "data: {\"type\":\"response.incomplete\"}\n\n",
                "data: {\"type\":\"error\",\"message\":\"secret\"}\n\n",
                "data: invalid\n\n",
                "data: {\"type\":\"response.completed\",\"response\":{\"status\":\"incomplete\"}}\n\n"
            })
                await Reject(async () => { await ChatGptConnection.ReadResponseAsync(new MemoryStream(Encoding.UTF8.GetBytes(sample)), null, default); }, "reject incomplete/invalid SSE " + checks);
            try
            {
                string limited = "data: {\"type\":\"response.failed\",\"response\":{\"error\":{\"code\":\"subscription_sharing_usage_limit_exceeded\",\"message\":\"sensitive-server-detail\"}}}\n\n";
                await ChatGptConnection.ReadResponseAsync(new MemoryStream(Encoding.UTF8.GetBytes(limited)), null, default);
                throw new Exception("quota error should fail");
            }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains("Limite di utilizzo") && !ex.Message.Contains("sensitive"), "streamed plan limit explains recovery without raw server detail"); }
            string terminal = "data: {\"type\":\"response.output_text.delta\",\"delta\":\"ok\"}\r\n\r\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\r\n\r\ndata: invalid\n\n";
            Check(await ChatGptConnection.ReadResponseAsync(new TinyStream(Encoding.UTF8.GetBytes(terminal)), null, default) == "ok", "fragmented SSE terminates at official completion");
            handler.RevokeFailures = 1;
            await connection.DisconnectAsync();
            Check(!connection.IsConnected && handler.Revokes == 2, "revocation retries temporary server failure and clears local secrets");
            using (var loggedOut = new ChatGptConnection(new Fake(), (_, _) => Task.CompletedTask, folder)) Check(!loggedOut.IsConnected, "logout persists without credentials");
            handler.BadIdentity = ""; await connection.ConnectAsync();
            Check(handler.ReusedRegistration && connection.IsConnected, "logout preserves registration for next login");
            handler.RevokeFailures = 100;
            await Reject(() => connection.DisconnectAsync(), "unconfirmed revocation informs caller");
            Check(!connection.IsConnected, "remote failure still clears local account credentials");
            using var launchFailure = new ChatGptConnection(new Fake(), (_, _) => throw new System.ComponentModel.Win32Exception("synthetic-sensitive-uri"), folder);
            try { await launchFailure.ConnectAsync(); throw new Exception("browser launch should fail"); }
            catch (InvalidOperationException ex) { Check(!ex.Message.Contains("synthetic-sensitive"), "browser exceptions never expose authorization URI"); }
            string corruptFolder = Path.Combine(folder, "corrupt"); Directory.CreateDirectory(corruptFolder);
            string corruptPath = Path.Combine(corruptFolder, "personal-account.dat"); byte[] invalidStore = [1, 2, 3]; File.WriteAllBytes(corruptPath, invalidStore);
            using (var corrupt = new ChatGptConnection(new Fake(), (_, _) => throw new Exception("Must not open browser"), corruptFolder))
            {
                Check(!corrupt.IsConnected && corrupt.CredentialLoadError is not null, "corrupt credential store fails closed");
                await Reject(() => corrupt.ConnectAsync(), "corrupt credentials not overwritten by new login");
                Check(File.ReadAllBytes(corruptPath).SequenceEqual(invalidStore), "corrupt store preserved for recovery");
            }
            var deniedHandler = new Fake { DenyPlan = true };
            string deniedFolder = Path.Combine(folder, "denied-plan");
            using (var denied = new ChatGptConnection(deniedHandler, deniedHandler.Browser, deniedFolder))
            {
                await Reject(() => denied.ConnectAsync(), "missing plan scope reports disabled inference");
                Check(!denied.IsConnected && denied.AccountDisplayName == "synthetic@example.test", "signed identity retained without plan permission");
                int requests = deniedHandler.Calls;
                await Reject(() => denied.GetModelsAsync(), "plan-disabled identity cannot request models or inference");
                Check(deniedHandler.Calls == requests, "plan-disabled identity makes no API call");
                deniedHandler.DenyPlan = false; await denied.ConnectAsync();
                Check(denied.IsConnected && deniedHandler.ReusedRegistration && deniedHandler.ExplicitConsent, "enable plan reuses issued registration with explicit consent");
            }
            foreach (string terminalCode in new[] { "invalid_grant", "invalid_refresh_token", "token_expired", "refresh_token_expired", "refresh_token_invalidated", "refresh_token_reused" })
            {
                var expiredHandler = new Fake { RefreshError = terminalCode };
                string expiredFolder = Path.Combine(folder, "expired-" + terminalCode);
                using var expired = new ChatGptConnection(expiredHandler, expiredHandler.Browser, expiredFolder);
                await expired.ConnectAsync();
                try { await expired.GetModelsAsync(); throw new Exception("terminal refresh should fail"); }
                catch (ChatGptServiceException ex) { Check(ex.ErrorCode == terminalCode && ex.RequestId == "req_fixture_support" && !ex.Message.Contains("sensitive"), "refresh error preserves sanitized support details " + terminalCode); }
                Check(!expired.IsConnected && expired.AccountDisplayName == "synthetic@example.test", "terminal refresh clears unusable credentials " + terminalCode);
                using (var restoredExpired = new ChatGptConnection(new Fake(), (_, _) => Task.CompletedTask, expiredFolder)) Check(!restoredExpired.IsConnected, "terminal clearing persisted " + terminalCode);
                expiredHandler.RefreshError = ""; await expired.ConnectAsync();
                Check(expired.IsConnected && expiredHandler.ReusedRegistration && !expiredHandler.ExplicitConsent, "terminal refresh recovery reuses registration " + terminalCode);
            }
            foreach (string temporary in new[] { "invalid_client", "server_error" })
            {
                var temporaryHandler = new Fake { RefreshError = temporary };
                string temporaryFolder = Path.Combine(folder, "temporary-" + temporary);
                using var temporaryConnection = new ChatGptConnection(temporaryHandler, temporaryHandler.Browser, temporaryFolder);
                await temporaryConnection.ConnectAsync(); byte[] original = File.ReadAllBytes(Path.Combine(temporaryFolder, "personal-account.dat"));
                await Reject(() => temporaryConnection.GetModelsAsync(), "non-terminal refresh failure reported " + temporary);
                Check(temporaryConnection.IsConnected && File.ReadAllBytes(Path.Combine(temporaryFolder, "personal-account.dat")).SequenceEqual(original), "non-terminal refresh failure preserves token set " + temporary);
            }
            Console.WriteLine($"All {checks} hermetic checks passed. No OpenAI account or inference request used.");
        }
        finally { Directory.Delete(folder, true); }
    }

    sealed class Fake : HttpMessageHandler
    {
        readonly RSA rsa = RSA.Create(2048);
        public int Calls, Refreshes, Revokes, RevokeFailures;
        public string Host = "", Nonce = "", Challenge = "", BadIdentity = "", LastRequest = "", RefreshError = "";
        public bool RejectedState, PkceValid, SawDynamicClient, RefreshResource, RefreshClient, ReusedRegistration, DenyPlan, ExplicitConsent, StableHost = true;
        static Dictionary<string, string> Query(string value) => value.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p.Length == 2 ? p[1] : ""));
        static string B64(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        public async Task Browser(Uri uri, CancellationToken token)
        {
            try
            {
            CheckUri(uri, "auth.openai.com"); var query = Query(uri.Query);
            if (Host.Length == 0) Host = query["ext_agent_host_id"]; else StableHost &= Host == query["ext_agent_host_id"];
            Nonce = query["nonce"]; Challenge = query["code_challenge"];
            bool dynamic = query["client_id"] == "dynamic_agent_client"; SawDynamicClient |= dynamic; ReusedRegistration = !dynamic;
            ExplicitConsent = query.GetValueOrDefault("prompt") == "consent";
            if (!dynamic && query["client_id"] != "fixture-client") throw new Exception("wrong reused client");
            if (query["resource"] != "https://api.openai.com/v1" || query["code_challenge_method"] != "S256") throw new Exception("missing official auth fields");
            var callback = new Uri(query["redirect_uri"]);
            if (callback.Host != "127.0.0.1" || callback.Scheme != "http" || callback.AbsolutePath != "/auth/callback") throw new Exception("unsafe callback");
            RejectedState = (await Callback(callback, "wrong-state", dynamic, token)).StartsWith("HTTP/1.1 400");
            if (!(await Callback(callback, query["state"], dynamic, token)).StartsWith("HTTP/1.1 200")) throw new Exception("callback not accepted");
            }
            catch (Exception ex) { throw new Exception("Synthetic browser callback failed", ex); }
        }
        async Task<string> Callback(Uri uri, string state, bool dynamic, CancellationToken token)
        {
            using var tcp = new TcpClient(); await tcp.ConnectAsync(IPAddress.Loopback, uri.Port, token);
            await using var stream = tcp.GetStream();
            string path = uri.AbsolutePath + "?code=fixture-code&state=" + state + (dynamic ? "&client_id=fixture-client" : "");
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: 127.0.0.1:{uri.Port}\r\nConnection: close\r\n\r\n"), token);
            using var reader = new StreamReader(stream); return await reader.ReadToEndAsync(token);
        }
        static void CheckUri(Uri uri, string host) { if (uri.Scheme != "https" || uri.Host != host || !uri.IsDefaultPort) throw new Exception("unexpected endpoint"); }
        string Jwt()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string header = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", kid = "fixture-key" }));
            string claims = B64(JsonSerializer.SerializeToUtf8Bytes(new { iss = BadIdentity == "issuer" ? "https://wrong.test" : "https://auth.openai.com", aud = BadIdentity == "audience" ? "wrong-client" : "fixture-client", sub = BadIdentity == "subject" ? "different-subject" : "synthetic-subject", email = "synthetic@example.test", iat = now - 60, exp = BadIdentity == "expired" ? now - 30 : now + 3600, nonce = BadIdentity == "nonce" ? "wrong-nonce" : Nonce }));
            string value = header + "." + claims;
            byte[] signature = rsa.SignData(Encoding.ASCII.GetBytes(value), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            if (BadIdentity == "signature") signature[0] ^= 1;
            return value + "." + B64(signature);
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++; var uri = request.RequestUri!;
            CheckUri(uri, uri.Host == "auth.openai.com" ? "auth.openai.com" : "api.openai.com");
            object body;
            switch (uri.AbsolutePath)
            {
                case "/.well-known/openid-configuration": body = new { issuer = "https://auth.openai.com", authorization_endpoint = "https://auth.openai.com/api/accounts/authorize", token_endpoint = "https://auth.openai.com/api/accounts/oauth/token", jwks_uri = "https://auth.openai.com/.well-known/jwks.json", revocation_endpoint = "https://auth.openai.com/api/accounts/oauth/revoke" }; break;
                case "/.well-known/jwks.json": var key = rsa.ExportParameters(false); body = new { keys = new[] { new { alg = "RS256", kty = "RSA", kid = "fixture-key", use = "sig", n = B64(key.Modulus!), e = B64(key.Exponent!) } } }; break;
                case "/api/accounts/oauth/token":
                    var fields = Query(await request.Content!.ReadAsStringAsync(cancellationToken));
                    bool refresh = fields["grant_type"] == "refresh_token";
                    if (refresh) { Refreshes++; RefreshClient = fields["client_id"] == "fixture-client"; RefreshResource = fields["resource"] == "https://api.openai.com/v1"; }
                    else PkceValid = B64(SHA256.HashData(Encoding.ASCII.GetBytes(fields["code_verifier"]))) == Challenge;
                    if (refresh && RefreshError.Length > 0)
                    {
                        var failure = new HttpResponseMessage(RefreshError == "server_error" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.BadRequest) { Content = new StringContent(JsonSerializer.Serialize(new { error = RefreshError, error_description = "sensitive-server-detail" }), Encoding.UTF8, "application/json") };
                        failure.Headers.Add("x-request-id", "req_fixture_support"); return failure;
                    }
                    body = new { access_token = "fixture-access-" + Calls, refresh_token = "fixture-refresh-" + Calls, token_type = "Bearer", scope = DenyPlan ? "openid profile email offline_access" : "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct", expires_in = refresh ? 3600 : 60, id_token = Jwt(), earliest_refresh_at = DateTimeOffset.UtcNow.AddSeconds(-1).ToUnixTimeSeconds() }; break;
                case "/api/accounts/oauth/revoke": Revokes++; return new HttpResponseMessage(Revokes <= RevokeFailures ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
                case "/v1/models":
                    if (request.Headers.Authorization?.Scheme != "Bearer") throw new Exception("missing bearer");
                    body = new { models = new[] { new { slug = "fixture-model", display_name = "Fixture Model", visibility = "list" }, new { slug = "hidden-model", display_name = "Hidden", visibility = "hidden" }, new { slug = "second-model", display_name = "Second Model", visibility = "list" } } }; break;
                case "/v1/responses":
                    LastRequest = await request.Content!.ReadAsStringAsync(cancellationToken);
                    var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new TinyStream(Encoding.UTF8.GetBytes("data: {\"type\":\"response.output_text.delta\",\"delta\":\"modifica più \"}\n\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"chiara\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n"))) };
                    response.Content.Headers.ContentType = new("text/event-stream"); return response;
                default: throw new Exception("Unexpected endpoint " + uri.AbsolutePath);
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        }
        protected override void Dispose(bool disposing) { if (disposing) rsa.Dispose(); base.Dispose(disposing); }
    }
    sealed class TinyStream(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => base.ReadAsync(buffer[..Math.Min(buffer.Length, 3)], cancellationToken);
    }
}

// Locks customer keys with Azure Key Vault. Each one is scrambled with its own new AES key, and only Key Vault can unlock that AES key.
// So a copy of ORBIT's saved file is useless by itself, and Azure records every unlock.
// ORBIT has no password for Key Vault: Azure gives this app its own identity. That identity needs one role on the key: Key Vault Crypto Service Encryption User
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

public sealed class KeyVaultLocker : IKeyLocker, IDisposable
{
    const string Version = "api-version=2025-07-01", Method = "RSA-OAEP-256", Mark = "kv1.";
    readonly string keyUrl, identityUrl, identityHeader, identityId;
    readonly HttpClient http;
    readonly object gate = new object();
    string token; DateTime tokenUntil;

    // keyUrl: https://<vault>.vault.azure.net/keys/<name>. identityUrl and identityHeader come from Azure (IDENTITY_ENDPOINT and IDENTITY_HEADER). identityId: AZURE_CLIENT_ID, when the app has an identity of its own choosing. handler is for tests
    public KeyVaultLocker(string keyUrl, string identityUrl, string identityHeader, string identityId = null, HttpMessageHandler handler = null)
    {
        Uri u;
        if (!Uri.TryCreate(keyUrl, UriKind.Absolute, out u) || u.Scheme != "https" || !u.Host.EndsWith(".vault.azure.net", StringComparison.OrdinalIgnoreCase) || u.Segments.Length != 3 || u.Segments[1] != "keys/")
            throw new InvalidOperationException("ORBIT_VAULT_KEY should look like https://<vault>.vault.azure.net/keys/<name>");
        this.keyUrl = u.GetLeftPart(UriPartial.Path); this.identityUrl = identityUrl; this.identityHeader = identityHeader; this.identityId = identityId;
        http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true }) { Timeout = TimeSpan.FromSeconds(10) };
    }
    public void Dispose() { http.Dispose(); }

    public string Lock(string secret)
    {
        byte[] key = RandomNumberGenerator.GetBytes(32), nonce = RandomNumberGenerator.GetBytes(12), text = Encoding.UTF8.GetBytes(secret), hidden = new byte[text.Length], tag = new byte[16];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, text, hidden, tag);
        // Ask for the newest version of the key, and remember which one was used, so replacing the key in Key Vault doesn't lock ORBIT out of the old ones
        string id = Json.Str(Json.Dict(Call(HttpMethod.Get, keyUrl, null), "key"), "kid");
        string wrapped = Json.Str(Call(HttpMethod.Post, Ours(id) + "/wrapkey", key), "value");
        if (wrapped == "") throw new InvalidDataException();
        return Mark + string.Join(".", Url64(Encoding.UTF8.GetBytes(id)), wrapped, Url64(nonce), Url64(hidden), Url64(tag));
    }

    public string Unlock(string locked)
    {
        string[] p = locked.StartsWith(Mark, StringComparison.Ordinal) ? locked.Substring(Mark.Length).Split('.') : new string[0];
        if (p.Length != 5) throw new InvalidDataException();
        byte[] key = From64(Json.Str(Call(HttpMethod.Post, Ours(Encoding.UTF8.GetString(From64(p[0]))) + "/unwrapkey", From64(p[1])), "value"));
        byte[] hidden = From64(p[3]), text = new byte[hidden.Length];
        using (var aes = new AesGcm(key, 16)) aes.Decrypt(From64(p[2]), hidden, From64(p[4]), text);   // also refuses if anything has been changed
        return Encoding.UTF8.GetString(text);
    }

    // Only ever this one key, whatever the saved file says
    string Ours(string id) { if (!id.StartsWith(keyUrl + "/", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(); return id; }

    Dictionary<string, object> Call(HttpMethod how, string url, byte[] value)
    {
        using (var ask = new HttpRequestMessage(how, url + "?" + Version))
        {
            ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token());
            if (value != null) ask.Content = new StringContent(Json.Write(new Dictionary<string, object> { { "alg", Method }, { "value", Url64(value) } }), Encoding.UTF8, "application/json");
            return Send(ask);
        }
    }

    // Azure's own proof that this is ORBIT. Kept until 5 minutes before it ends
    string Token()
    {
        lock (gate)
        {
            if (token != null && tokenUntil > DateTime.UtcNow) return token;
            if (string.IsNullOrEmpty(identityUrl)) throw new InvalidOperationException("This app has no identity. Turn on Identity in the Azure portal");
            using (var ask = new HttpRequestMessage(HttpMethod.Get, identityUrl + "?resource=https%3A%2F%2Fvault.azure.net&api-version=2019-08-01" + (string.IsNullOrEmpty(identityId) ? "" : "&client_id=" + Uri.EscapeDataString(identityId))))
            {
                ask.Headers.Add("X-IDENTITY-HEADER", identityHeader);
                var r = Send(ask); long until;
                if (Json.Str(r, "access_token") == "") throw new InvalidDataException();
                token = Json.Str(r, "access_token");
                tokenUntil = long.TryParse(Json.Str(r, "expires_on"), out until) ? DateTimeOffset.FromUnixTimeSeconds(until).UtcDateTime.AddMinutes(-5) : DateTime.UtcNow.AddMinutes(5);
                return token;
            }
        }
    }

    Dictionary<string, object> Send(HttpRequestMessage ask)
    {
        using (var answer = http.Send(ask))
        {
            answer.EnsureSuccessStatusCode();
            using (var r = new StreamReader(answer.Content.ReadAsStream(), Encoding.UTF8)) return (Dictionary<string, object>)Json.Read(r.ReadToEnd());
        }
    }

    static string Url64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    static byte[] From64(string s) { s = s.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=')); }
}

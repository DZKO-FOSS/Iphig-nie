// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace BnfNouveautes.Core.Enrichissement;

/// <summary>
/// Client Google Books (https://www.googleapis.com/books/v1/volumes?q=isbn:…).
/// Sans clé d'API, Google applique un quota quotidien partagé par tous les utilisateurs sans clé,
/// souvent épuisé : une clé gratuite (variable d'environnement BNFNOUVEAUTES_CLE_GOOGLE ou
/// « CleGoogleBooks » dans preferences.json) le rend fiable.
/// </summary>
public sealed class GoogleBooksClient : IDisposable
{
    public const string VariableCle = "BNFNOUVEAUTES_CLE_GOOGLE";

    /// <summary>
    /// Limiteur partagé par toute l'application (enrichissement et couvertures) : environ 1 requête par seconde,
    /// et pause jusqu'au renouvellement du quota quand Google répond « quota quotidien dépassé ».
    /// </summary>
    public static Limiteur LimiteurPartage { get; } = new(Sources.GoogleBooks, 1);

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string? _cle;

    public Limiteur Limiteur { get; init; } = LimiteurPartage;

    public GoogleBooksClient(string? cle = null, HttpClient? http = null)
    {
        _cle = string.IsNullOrWhiteSpace(cle) ? Environment.GetEnvironmentVariable(VariableCle) : cle.Trim();
        _ownsHttp = http == null;
        _http = http ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("BnfNouveautes-Prototype/0.1");
    }

    public bool AvecCle => !string.IsNullOrEmpty(_cle);

    public string Url(string ean) =>
        $"https://www.googleapis.com/books/v1/volumes?q=isbn:{ean}" + (AvecCle ? $"&key={Uri.EscapeDataString(_cle!)}" : "");

    public async Task<DonneesSource> ChercherAsync(string ean, CancellationToken ct = default)
    {
        await Limiteur.AttendreAsync(ct).ConfigureAwait(false);
        string json;
        try
        {
            using var resp = await _http.GetAsync(Url(ean), ct).ConfigureAwait(false);
            json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests || (resp.StatusCode == HttpStatusCode.Forbidden && json.Contains("rateLimitExceeded")))
                throw Limiteur.Refus(QuotaQuotidien(json) ? "quota quotidien dépassé" : "trop de requêtes",
                    QuotaQuotidien(json) ? RenouvellementQuota(DateTime.UtcNow) : null);
            if ((int)resp.StatusCode >= 500) throw Limiteur.Refus($"HTTP {(int)resp.StatusCode}");
            resp.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw Limiteur.Refus(ex.Message);
        }
        Limiteur.Succes();
        return Lire(json);
    }

    private static bool QuotaQuotidien(string json) => json.Contains("per day", StringComparison.OrdinalIgnoreCase);

    /// <summary>Le quota quotidien de Google se renouvelle à minuit, heure du Pacifique (heure locale renvoyée).</summary>
    public static DateTime RenouvellementQuota(DateTime utc)
    {
        TimeZoneInfo pacifique;
        try { pacifique = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"); }
        catch (TimeZoneNotFoundException) { pacifique = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles"); }
        var la = TimeZoneInfo.ConvertTimeFromUtc(utc, pacifique);
        var minuit = DateTime.SpecifyKind(la.Date.AddDays(1).AddMinutes(5), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(minuit, pacifique).ToLocalTime();
    }

    /// <summary>Lit une réponse « volumes » de Google Books (premier volume).</summary>
    public static DonneesSource Lire(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var racine = doc.RootElement;
        if (!racine.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0)
            return new DonneesSource { Statut = StatutRecherche.Absent };

        var item = items[0];
        var d = new DonneesSource { Statut = StatutRecherche.Trouve, Identifiant = Texte(item, "id") };
        if (item.TryGetProperty("volumeInfo", out var info))
        {
            d.Resume = Texte(info, "description");
            d.DatePublication = Texte(info, "publishedDate");
            d.Langue = Texte(info, "language");
            if (info.TryGetProperty("pageCount", out var p) && p.TryGetInt32(out var pages) && pages > 0) d.Pages = pages;
            if (info.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Array)
                d.Categories = cats.EnumerateArray().Select(c => c.GetString() ?? "").Where(c => c.Length > 0).ToList();
            if (info.TryGetProperty("imageLinks", out var liens))
                d.Vignette = (Texte(liens, "thumbnail") is { Length: > 0 } t ? t : Texte(liens, "smallThumbnail"))
                    .Replace("http://", "https://").Replace("&edge=curl", "");
        }
        if (item.TryGetProperty("saleInfo", out var vente))
        {
            foreach (var nom in new[] { "listPrice", "retailPrice" })
            {
                if (vente.TryGetProperty(nom, out var prix) && Texte(prix, "currencyCode") == "EUR"
                    && prix.TryGetProperty("amount", out var montant) && montant.TryGetDecimal(out var m) && m > 0)
                {
                    d.PrixEuros = m;
                    break;
                }
            }
        }
        return d;
    }

    private static string Texte(JsonElement e, string nom) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}

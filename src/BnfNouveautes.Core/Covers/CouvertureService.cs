// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Covers;

/// <summary>
/// Trouve la couverture d'un livre et la garde en cache sur le disque.
/// Ordre des sources : BnF (si la notice signale une couverture numérisée),
/// puis Open Library, puis Google Books (par ISBN). Aucune clé d'API n'est nécessaire.
/// </summary>
public sealed class CouvertureService : IDisposable
{
    /// <summary>Après un échec sur toutes les sources, on ne réessaie pas avant ce délai.</summary>
    public TimeSpan DelaiNouvelEssai { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Taille minimale d'une vraie image (évite les pixels transparents de remplacement).</summary>
    public int TailleMinimale { get; init; } = 1000;

    public string DossierCache { get; }

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly Func<byte[], byte[]>? _redimensionner;
    private readonly SemaphoreSlim _limite = new(4);
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]?>>> _enCours = new();

    /// <param name="dossierCache">Dossier des miniatures (par défaut %LOCALAPPDATA%\BnfNouveautes\couvertures).</param>
    /// <param name="redimensionner">Optionnel : réduit l'image avant de l'écrire dans le cache.</param>
    public CouvertureService(string? dossierCache = null, HttpClient? http = null, Func<byte[], byte[]>? redimensionner = null)
    {
        DossierCache = dossierCache ?? Path.Combine(
            Storage.DossierDonnees.Chemin, "couvertures");
        _ownsHttp = http == null;
        _http = http ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("BnfNouveautes-Prototype/0.1");
        _redimensionner = redimensionner;
    }

    /// <summary>Clé de cache : l'EAN (ISBN-13 sans tirets) ou, à défaut, l'ARK.</summary>
    public static string Cle(Book livre)
    {
        var ean = Ean(livre);
        if (ean.Length > 0) return ean;
        var brut = string.IsNullOrEmpty(livre.Ark) ? livre.RecordId : livre.Ark;
        return string.Concat(brut.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
    }

    /// <summary>Renvoie les octets de l'image (depuis le cache ou Internet), ou null si aucune source n'en a.</summary>
    /// <param name="toujoursUtile">
    /// Optionnel : vérifié juste avant de partir sur Internet (après l'attente d'une place libre).
    /// S'il renvoie faux (ligne de la grille déjà recyclée), le téléchargement est abandonné
    /// avec <see cref="OperationCanceledException"/>, sans rien noter dans le cache.
    /// </param>
    public Task<byte[]?> ObtenirAsync(Book livre, CancellationToken ct = default, Func<bool>? toujoursUtile = null)
    {
        var cle = Cle(livre);
        if (cle.Length == 0) return Task.FromResult<byte[]?>(null);

        var lazy = _enCours.GetOrAdd(cle, _ => new Lazy<Task<byte[]?>>(() => ChargerAsync(livre, cle, ct, toujoursUtile)));
        return AttendreEtNettoyer(cle, lazy);
    }

    private async Task<byte[]?> AttendreEtNettoyer(string cle, Lazy<Task<byte[]?>> lazy)
    {
        try { return await lazy.Value.ConfigureAwait(false); }
        finally { _enCours.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]?>>>(cle, lazy)); }
    }

    private async Task<byte[]?> ChargerAsync(Book livre, string cle, CancellationToken ct, Func<bool>? toujoursUtile)
    {
        var fichier = Path.Combine(DossierCache, cle + ".jpg");
        var absent = Path.Combine(DossierCache, cle + ".absent");

        if (File.Exists(fichier)) return await File.ReadAllBytesAsync(fichier, ct).ConfigureAwait(false);
        if (File.Exists(absent) && DateTime.UtcNow - File.GetLastWriteTimeUtc(absent) < DelaiNouvelEssai) return null;

        byte[]? image = null;
        var essai = new Essai();
        await _limite.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (toujoursUtile != null && !toujoursUtile()) throw new OperationCanceledException("Couverture plus affichée.");
            image = await DepuisBnfAsync(livre, ct).ConfigureAwait(false)
                    ?? await DepuisOpenLibraryAsync(livre, ct).ConfigureAwait(false)
                    ?? await DepuisGoogleBooksAsync(livre, essai, ct).ConfigureAwait(false);
        }
        finally
        {
            _limite.Release();
        }

        Directory.CreateDirectory(DossierCache);
        // Google Books n'a pas pu répondre (quota, refus) : pas de marque « absent », on réessaiera plus tard.
        if (image == null && essai.GoogleIndisponible) return null;
        if (image == null)
        {
            await File.WriteAllTextAsync(absent, DateTime.UtcNow.ToString("O"), ct).ConfigureAwait(false);
            return null;
        }

        if (_redimensionner != null)
        {
            try { image = _redimensionner(image); }
            catch { /* image illisible : on garde l'originale */ }
        }
        await File.WriteAllBytesAsync(fichier, image, ct).ConfigureAwait(false);
        if (File.Exists(absent)) File.Delete(absent);
        return image;
    }

    private Task<byte[]?> DepuisBnfAsync(Book livre, CancellationToken ct) =>
        livre.ACouverture && livre.UrlCouverture.Length > 0
            ? TelechargerImageAsync(livre.UrlCouverture, ct)
            : Task.FromResult<byte[]?>(null);

    private Task<byte[]?> DepuisOpenLibraryAsync(Book livre, CancellationToken ct)
    {
        var ean = Ean(livre);
        return ean.Length == 0
            ? Task.FromResult<byte[]?>(null)
            : TelechargerImageAsync($"https://covers.openlibrary.org/b/isbn/{ean}-M.jpg?default=false", ct);
    }

    private sealed class Essai
    {
        public bool GoogleIndisponible;
    }

    /// <summary>Limite de débit et pause de quota partagées avec l'enrichissement (null : aucune limite, pour les tests).</summary>
    public Enrichissement.Limiteur? LimiteurGoogle { get; init; } = Enrichissement.GoogleBooksClient.LimiteurPartage;

    /// <summary>Clé d'API Google Books facultative.</summary>
    public string? CleGoogle { get; set; }

    private async Task<byte[]?> DepuisGoogleBooksAsync(Book livre, Essai essai, CancellationToken ct)
    {
        var ean = Ean(livre);
        if (ean.Length == 0) return null;
        try
        {
            if (LimiteurGoogle != null) await LimiteurGoogle.AttendreAsync(ct).ConfigureAwait(false);
            var cle = CleGoogle ?? Environment.GetEnvironmentVariable(Enrichissement.GoogleBooksClient.VariableCle);
            var url = $"https://www.googleapis.com/books/v1/volumes?q=isbn:{ean}&fields=items(volumeInfo/imageLinks)"
                      + (string.IsNullOrWhiteSpace(cle) ? "" : $"&key={Uri.EscapeDataString(cle.Trim())}");
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests || resp.StatusCode == HttpStatusCode.Forbidden || (int)resp.StatusCode >= 500)
            {
                essai.GoogleIndisponible = true;
                var corps = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                LimiteurGoogle?.Refus("refus (couvertures)",
                    corps.Contains("per day", StringComparison.OrdinalIgnoreCase) ? Enrichissement.GoogleBooksClient.RenouvellementQuota(DateTime.UtcNow) : null);
                return null;
            }
            if (!resp.IsSuccessStatusCode) return null;
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var lien = LienGoogleBooks(json);
            return lien == null ? null : await TelechargerImageAsync(lien, ct).ConfigureAwait(false);
        }
        catch (Enrichissement.SourceIndisponibleException)
        {
            essai.GoogleIndisponible = true; // en pause (quota) : on réessaiera plus tard
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            essai.GoogleIndisponible = ex is not JsonException;
            return null;
        }
    }

    /// <summary>Extrait l'URL de la vignette d'une réponse Google Books (en https, sans effet « page cornée »).</summary>
    public static string? LienGoogleBooks(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.GetArrayLength() == 0) return null;
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("volumeInfo", out var info) || !info.TryGetProperty("imageLinks", out var liens)) continue;
            foreach (var nom in new[] { "thumbnail", "smallThumbnail" })
            {
                if (liens.TryGetProperty(nom, out var v) && v.GetString() is { Length: > 0 } url)
                    return url.Replace("http://", "https://").Replace("&edge=curl", "");
            }
        }
        return null;
    }

    private async Task<byte[]?> TelechargerImageAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
            var octets = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return octets.Length >= TailleMinimale ? octets : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static string Ean(Book livre)
    {
        var brut = livre.Ean.Length > 0 ? livre.Ean : livre.Isbn;
        var chiffres = new string(brut.Where(c => char.IsDigit(c) || c is 'X' or 'x').ToArray());
        return chiffres.Length is 10 or 13 ? chiffres : "";
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
        _limite.Dispose();
    }
}

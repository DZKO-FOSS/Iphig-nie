// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Net;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Bnf;

/// <summary>Source de notices (l'API SRU de la BnF, ou une source simulée dans les tests).</summary>
public interface ISourceNotices
{
    /// <summary>Toutes les notices d'une requête CQL, page par page (chaque page donne le nombre total).</summary>
    IAsyncEnumerable<SruPage> ParcourirAsync(string requeteCql, CancellationToken ct = default);
}

/// <summary>
/// Client minimal de l'API SRU du catalogue général de la BnF
/// (https://catalogue.bnf.fr/api/SRU). Aucune clé n'est nécessaire.
/// </summary>
public sealed class BnfSruClient : ISourceNotices, IDisposable
{
    public const string BaseUrl = "https://catalogue.bnf.fr/api/SRU";

    /// <summary>Taille de page. L'API accepte jusqu'à 1000 ; 500 limite le nombre d'appels sans réponses trop lourdes.</summary>
    public int TaillePage { get; init; } = 500;

    /// <summary>Pause entre deux appels, par courtoisie envers le service de la BnF.</summary>
    public TimeSpan PauseEntreAppels { get; init; } = TimeSpan.FromMilliseconds(300);

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public BnfSruClient(HttpClient? http = null)
    {
        _ownsHttp = http == null;
        _http = http ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(120),
        };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("BnfNouveautes-Prototype/0.1");
    }

    /// <summary>
    /// Requête CQL : livres de la Bibliographie nationale française dont la notice a été créée
    /// entre <paramref name="du"/> (inclus) et <paramref name="au"/> (exclu).
    /// </summary>
    public static string RequeteNouveautes(DateTime du, DateTime au) =>
        "bib.FrenchNationalBibliography all \"Books\"" +
        $" and bib.creationdate >= \"{du.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}\"" +
        $" and bib.creationdate < \"{au.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}\"";

    /// <summary>
    /// Requête CQL : livres de la Bibliographie nationale française dont la notice a été créée ou modifiée
    /// depuis <paramref name="depuis"/> (inclus). Rattrape aussi les notices anciennes validées récemment.
    /// </summary>
    public static string RequeteModifiees(DateTime depuis) =>
        "bib.FrenchNationalBibliography all \"Books\"" +
        $" and bib.lastmodificationdate >= \"{depuis.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}\"";

    public static string ConstruireUrl(string requeteCql, int debut, int nombre) =>
        $"{BaseUrl}?version=1.2&operation=searchRetrieve&recordSchema=unimarcXchange" +
        $"&maximumRecords={nombre}&startRecord={debut}&query={Uri.EscapeDataString(requeteCql)}";

    public async Task<SruPage> RechercherAsync(string requeteCql, int debut, int nombre, CancellationToken ct = default)
    {
        var url = ConstruireUrl(requeteCql, debut, nombre);
        Exception? derniere = null;
        for (int tentative = 1; tentative <= 3; tentative++)
        {
            try
            {
                using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                if ((int)resp.StatusCode >= 500 || resp.StatusCode == HttpStatusCode.TooManyRequests)
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
                resp.EnsureSuccessStatusCode();
                var xml = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return UnimarcParser.ParseResponse(xml);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                derniere = ex;
                await Task.Delay(TimeSpan.FromSeconds(2 * tentative), ct).ConfigureAwait(false);
            }
        }
        throw new BnfApiException($"Impossible de joindre l'API de la BnF ({derniere?.Message}).", derniere);
    }

    /// <summary>Récupère toutes les notices d'une requête, page par page.</summary>
    public async IAsyncEnumerable<SruPage> ParcourirAsync(string requeteCql,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        int debut = 1;
        while (true)
        {
            var page = await RechercherAsync(requeteCql, debut, TaillePage, ct).ConfigureAwait(false);
            yield return page;
            // (une page peut ne contenir que des notices en erreur : on continue tant que la position avance)
            if (page.PositionSuivante is not { } suivante || suivante <= debut || suivante > page.NombreTotal) yield break;
            debut = suivante;
            await Task.Delay(PauseEntreAppels, ct).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}

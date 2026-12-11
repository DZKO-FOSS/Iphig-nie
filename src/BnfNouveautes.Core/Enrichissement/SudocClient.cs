// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using BnfNouveautes.Core.Bnf;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Enrichissement;

/// <summary>
/// Client du Sudoc (catalogue des bibliothèques universitaires, ABES). Gratuit, sans clé.
/// 1. https://www.sudoc.fr/services/isbn2ppn/{isbn}&amp;format=text/json : ISBN → PPN (404 si absent) ;
/// 2. https://www.sudoc.fr/{ppn}.xml : notice UNIMARC (MARCXML), dont les exemplaires (zone 930, une par bibliothèque).
/// </summary>
public sealed class SudocClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    /// <summary>3 requêtes par seconde au plus (une recherche = 2 requêtes).</summary>
    public Limiteur Limiteur { get; } = new(Sources.Sudoc, 3);

    public SudocClient(HttpClient? http = null)
    {
        _ownsHttp = http == null;
        _http = http ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("BnfNouveautes-Prototype/0.1");
    }

    /// <summary>Cherche un livre par EAN / ISBN-13. Lève <see cref="SourceIndisponibleException"/> si le Sudoc refuse ou ne répond pas.</summary>
    public async Task<DonneesSource> ChercherAsync(string ean, CancellationToken ct = default)
    {
        var json = await GetAsync($"https://www.sudoc.fr/services/isbn2ppn/{ean}&format=text/json", ct).ConfigureAwait(false);
        var ppn = json == null ? null : PpnDepuisIsbn2ppn(json);
        if (ppn == null) return new DonneesSource { Statut = StatutRecherche.Absent };

        var xml = await GetAsync($"https://www.sudoc.fr/{ppn}.xml", ct).ConfigureAwait(false);
        if (xml == null) return new DonneesSource { Statut = StatutRecherche.Absent };
        var d = LireNotice(xml);
        d.Identifiant = ppn;
        return d;
    }

    /// <summary>PPN d'une réponse isbn2ppn ; préfère une notice avec exemplaires (« result ») à une sans (« resultNoHolding »).</summary>
    public static string? PpnDepuisIsbn2ppn(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("sudoc", out var sudoc) || !sudoc.TryGetProperty("query", out var query)) return null;
        foreach (var nom in new[] { "result", "resultNoHolding" })
        {
            if (!query.TryGetProperty(nom, out var res)) continue;
            var premier = res.ValueKind == JsonValueKind.Array ? res.EnumerateArray().FirstOrDefault() : res;
            if (premier.ValueKind == JsonValueKind.Object && premier.TryGetProperty("ppn", out var ppn) && ppn.GetString() is { Length: > 0 } p)
                return p;
        }
        return null;
    }

    /// <summary>Extrait d'une notice Sudoc (MARCXML) ce qui peut compléter une notice BnF.</summary>
    public static DonneesSource LireNotice(string xml)
    {
        var record = Charger(xml);
        var livre = UnimarcParser.ParseRecordQuelconque(record);
        return new DonneesSource
        {
            Statut = StatutRecherche.Trouve,
            Resume = livre.Resume,
            Sujets = livre.Sujets,
            Pages = livre.PagesNotice,
            PrixEuros = livre.PrixEuros,
            DatePublication = livre.DatePublication,
            Langue = livre.Langue,
            Bibliotheques = UnimarcParser.SousZones(record, "930", "b").Where(s => s.Length > 0).Distinct().Count(),
        };
    }

    /// <summary>Notice Sudoc complète, pour un livre absent de la BnF (découverte).</summary>
    public static Book LireLivre(XElement record)
    {
        var livre = UnimarcParser.ParseRecordQuelconque(record);
        livre.Origine = Sources.Sudoc;
        // Le Sudoc utilise d'autres classifications en zone 686 : on ne garde que le cadre de la Bibliographie nationale.
        var cadreBnf = record.Elements().Any(f => f.Name.LocalName == "datafield" && (string?)f.Attribute("tag") == "686"
            && f.Elements().Any(s => (string?)s.Attribute("code") == "2" && s.Value.Contains("Bibliographie nationale", StringComparison.OrdinalIgnoreCase)));
        if (!cadreBnf)
        {
            livre.CodeGenre = CadreDepuisDewey(livre.Dewey, livre.FormesRameau);
            livre.Genre = CadreClassement.Libelle(livre.CodeGenre);
        }
        return livre;
    }

    /// <summary>
    /// Rubrique approchée du cadre de classement BnF à partir de l'indice Dewey (zone 676) et des genres/formes RAMEAU :
    /// les littératures (8xx) selon la forme (roman, poésie, théâtre, BD, jeunesse), sinon l'indice à 3 chiffres,
    /// à la dizaine puis à la centaine, s'il existe dans le cadre. Vide si rien ne correspond.
    /// </summary>
    public static string CadreDepuisDewey(string dewey, IReadOnlyCollection<string> formes)
    {
        bool Forme(string debut) => formes.Any(f => f.StartsWith(debut, StringComparison.OrdinalIgnoreCase));
        if (FamillesGenre.EstJeunesse(formes.ToList())) return "809";
        if (Forme("Bandes dessinées") || Forme("Mangas") || Forme("Romans graphiques")) return "805";
        var chiffres = new string(dewey.TakeWhile(c => char.IsDigit(c)).ToArray());
        if (chiffres.Length < 3) return Forme("Romans") || Forme("Fictions") ? "803" : "";
        var code = chiffres[..3];
        if (code[0] == '8')
        {
            if (Forme("Romans") || Forme("Nouvelles") || Forme("Fictions") || code[2] == '3') return "803";
            if (Forme("Poésie") || code[2] == '1') return "801";
            if (Forme("Théâtre") || code[2] == '2') return "802";
            if (code[2] == '4') return "804";
            return "800";
        }
        foreach (var candidat in new[] { code, code[..2] + "0", code[..1] + "00" })
            if (CadreClassement.Libelles.ContainsKey(candidat)) return candidat;
        return "";
    }

    public static XElement Charger(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader).Root ?? throw new XmlException("Notice Sudoc vide.");
    }

    /// <summary>GET avec limite de débit. Null si 404 ; <see cref="SourceIndisponibleException"/> si refus ou panne.</summary>
    private async Task<string?> GetAsync(string url, CancellationToken ct)
    {
        await Limiteur.AttendreAsync(ct).ConfigureAwait(false);
        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound) { Limiteur.Succes(); return null; }
            if (resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500)
                throw Limiteur.Refus($"HTTP {(int)resp.StatusCode}", resp.Headers.RetryAfter?.Delta is { } d ? Limiteur.Maintenant() + d : null);
            resp.EnsureSuccessStatusCode();
            Limiteur.Succes();
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw Limiteur.Refus(ex.Message);
        }
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}

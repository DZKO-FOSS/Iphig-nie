// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BnfNouveautes.Core.Enrichissement;

/// <summary>Panier du compte Moccam (web service ws_liste_paniers).</summary>
public sealed record PanierMoccam(string Id, string Description, string DateCreation, int? NombreNotices)
{
    public string Affichage =>
        (Description.Length > 0 ? Description : $"Panier {Id}")
        + (NombreNotices is { } n ? $" ({n} notice(s))" : "")
        + (DateCreation.Length > 0 ? $" · {DateCreation}" : "");
}

/// <summary>Identifiants refusés par Moccam.</summary>
public sealed class IdentifiantsRefusesException : Exception
{
    public IdentifiantsRefusesException(string message) : base(message) { }
}

/// <summary>
/// Le site moccam-en-ligne.fr répond par un défi anti-robots (Cloudflare) au lieu du web service :
/// aucun programme ne peut l'appeler tant que Moccam n'exempte pas ses web services de cette protection.
/// </summary>
public sealed class MoccamBloqueException : Exception
{
    public const string Explication =
        "Moccam bloque les appels des programmes : le site moccam-en-ligne.fr est protégé par un filtre anti-robots (Cloudflare) "
        + "qui répond par une page de vérification au lieu du web service. Ce n'est pas un problème d'identifiants. "
        + "Il faut que Moccam autorise ses web services (à demander à moccam@free.fr, voir le tutoriel docs/MOCCAM.md). "
        + "En attendant : exportez le panier sur le site Moccam, puis « Notices » > « Importer des notices ».";

    public MoccamBloqueException() : base(Explication) { }
}

/// <summary>
/// Client des web services Moccam en ligne (notices UNIMARC au format ISO 2709).
/// Identifiants passés en paramètres d'URL (field_login_mel_utilisateur / field_pwd_mel_utilisateur), comme le prévoit le service :
/// ils ne sont jamais écrits dans le journal ni dans les messages (URL masquée). Une requête par seconde au plus.
/// </summary>
public sealed class MoccamClient
{
    public const string AdresseParDefaut = "https://moccam-en-ligne.fr/rechercher/";

    /// <summary>
    /// Faux tant que moccam-en-ligne.fr bloque les programmes (filtre anti-robots Cloudflare, constaté le 11/12/2026) :
    /// l'interface grise alors les actions Moccam en ligne. Passer à vrai quand Moccam aura débloqué ses web services.
    /// </summary>
    public static bool WebServicesDisponibles => false;
    private const string ParamLogin = "field_login_mel_utilisateur";
    private const string ParamMotDePasse = "field_pwd_mel_utilisateur";

    private readonly HttpClient _http;
    private readonly string _login;
    private readonly string _motDePasse;
    public Uri Adresse { get; }
    public Limiteur Limiteur { get; init; } = new("Moccam", 1);

    public MoccamClient(string login, string motDePasse, string? adresse = null, HttpClient? http = null)
    {
        _login = login;
        _motDePasse = motDePasse;
        var a = string.IsNullOrWhiteSpace(adresse) ? AdresseParDefaut : adresse.Trim();
        if (!a.EndsWith('/')) a += "/";
        Adresse = new Uri(a);
        if (Adresse.Scheme is not ("http" or "https")) throw new ArgumentException("Adresse Moccam invalide (http ou https attendu).");
        _http = http ?? CreerHttp();
    }

    /// <summary>Vrai si l'adresse est en http : identifiants transmis en clair.</summary>
    public bool EnClair => Adresse.Scheme == "http";

    private static HttpClient CreerHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Iphigenie-Prototype/0.1");
        return h;
    }

    public Uri Url(string script, params (string Nom, string Valeur)[] parametres)
    {
        var q = new StringBuilder();
        q.Append(ParamLogin).Append('=').Append(Uri.EscapeDataString(_login));
        q.Append('&').Append(ParamMotDePasse).Append('=').Append(Uri.EscapeDataString(_motDePasse));
        foreach (var (nom, valeur) in parametres) q.Append('&').Append(nom).Append('=').Append(Uri.EscapeDataString(valeur));
        return new Uri(Adresse, script + "?" + q);
    }

    /// <summary>URL sans identifiants, pour le journal.</summary>
    public static string Masquer(Uri url) => Masquer(url.ToString());

    public static string Masquer(string url) =>
        Regex.Replace(url, $@"({ParamLogin}|{ParamMotDePasse})=[^&#]*", "$1=***");

    /// <summary>Paniers du compte (sert aussi de test de connexion).</summary>
    public async Task<List<PanierMoccam>> ListerPaniersAsync(CancellationToken ct = default)
    {
        var (octets, _) = await GetAsync(Url("ws_liste_paniers.php"), ct);
        return LirePaniers(Texte(octets));
    }

    /// <summary>Notice d'un livre au format ISO 2709 (null si Moccam ne la connaît pas).</summary>
    public async Task<byte[]?> ExporterEanAsync(string ean, CancellationToken ct = default)
    {
        var (octets, _) = await GetAsync(Url("exporter_ean.php", ("EAN", ean)), ct);
        return EstIso2709(octets) ? octets : null;
    }

    /// <summary>Notices d'un panier : le service renvoie des liens vers des fichiers ISO 2709, téléchargés à la suite.</summary>
    public async Task<List<byte[]>> ExporterPanierAsync(string idPanier, CancellationToken ct = default)
    {
        var (octets, _) = await GetAsync(Url("ws_exporter_pan.php", ("cookie_panier", idPanier)), ct);
        if (EstIso2709(octets)) return new() { octets }; // export direct
        var fichiers = new List<byte[]>();
        foreach (var lien in LiensExport(Texte(octets), Adresse))
        {
            var (f, _) = await GetAsync(lien, ct);
            if (EstIso2709(f)) fichiers.Add(f);
        }
        return fichiers;
    }

    private async Task<(byte[] Octets, string Type)> GetAsync(Uri url, CancellationToken ct)
    {
        await Limiteur.AttendreAsync(ct);
        HttpResponseMessage r;
        try
        {
            r = await _http.GetAsync(url, ct);
        }
        catch (HttpRequestException ex)
        {
            // Le message d'origine peut contenir l'adresse : on le remplace.
            throw new HttpRequestException($"Moccam injoignable ({Masquer(url)}) : {ex.InnerException?.Message ?? ex.Message}".Replace(_motDePasse.Length > 0 ? _motDePasse : "\0", "***"));
        }
        using (r)
        {
            if (EstBlocageAntiRobots(r.StatusCode, r.Headers.TryGetValues("cf-mitigated", out var cf) ? cf : Array.Empty<string>()))
                throw new MoccamBloqueException();
            if (r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new IdentifiantsRefusesException($"Moccam refuse l'accès (HTTP {(int)r.StatusCode}) : identifiant ou mot de passe incorrect, ou compte sans accès aux web services.");
            if ((int)r.StatusCode == 429 || (int)r.StatusCode >= 500)
                throw Limiteur.Refus($"Moccam indisponible (HTTP {(int)r.StatusCode}).");
            if (!r.IsSuccessStatusCode)
                throw new HttpRequestException($"Moccam : réponse HTTP {(int)r.StatusCode} pour {Masquer(url)}.");
            Limiteur.Succes();
            var octets = await r.Content.ReadAsByteArrayAsync(ct);
            if (octets.Length == 0) throw new InvalidDataException("Moccam a renvoyé une réponse vide.");
            if (!EstIso2709(octets) && RefusDansTexte(Texte(octets)))
                throw new IdentifiantsRefusesException("Moccam refuse les identifiants (identifiant ou mot de passe incorrect).");
            return (octets, r.Content.Headers.ContentType?.MediaType ?? "");
        }
    }

    /// <summary>Réponse « défi » de Cloudflare (en-tête cf-mitigated: challenge, HTTP 403 ou 503) : le service n'a pas été atteint.</summary>
    public static bool EstBlocageAntiRobots(HttpStatusCode statut, IEnumerable<string> cfMitigated) =>
        statut is HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable
        && cfMitigated.Any(v => v.Contains("challenge", StringComparison.OrdinalIgnoreCase) || v.Contains("block", StringComparison.OrdinalIgnoreCase));

    private static string Texte(byte[] octets)
    {
        try { return new UTF8Encoding(false, true).GetString(octets).TrimStart('﻿'); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(octets); }
    }

    /// <summary>Une notice ISO 2709 commence par 5 chiffres (longueur) et contient le séparateur de notice.</summary>
    public static bool EstIso2709(byte[] o) =>
        o.Length >= 26 && o.Take(5).All(b => b is >= (byte)'0' and <= (byte)'9') && Array.IndexOf(o, (byte)0x1D) > 0;

    /// <summary>Réponse texte (HTML ou JSON) signalant des identifiants refusés.</summary>
    public static bool RefusDansTexte(string texte)
    {
        var t = texte.ToLowerInvariant();
        if (t.TrimStart().StartsWith('[')) return false; // liste JSON : réponse normale
        return t.Contains("mot de passe") || t.Contains("identifiant") && (t.Contains("incorrect") || t.Contains("invalide") || t.Contains("inconnu"))
            || t.Contains("authentification") || t.Contains("non autoris") || t.Contains("acces refuse") || t.Contains("accès refusé");
    }

    /// <summary>
    /// Lit la liste des paniers. Le service renvoie un tableau d'objets dont la casse des clés varie
    /// (ID_panier / id_panier, Description / description…) : les clés sont comparées sans tenir compte de la casse.
    /// </summary>
    public static List<PanierMoccam> LirePaniers(string json)
    {
        var r = new List<PanierMoccam>();
        if (string.IsNullOrWhiteSpace(json)) return r;
        using var doc = JsonDocument.Parse(json);
        foreach (var o in Objets(doc.RootElement))
        {
            string Champ(params string[] noms)
            {
                foreach (var p in o.EnumerateObject())
                    if (noms.Any(n => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)))
                        return p.Value.ValueKind switch
                        {
                            JsonValueKind.String => p.Value.GetString() ?? "",
                            JsonValueKind.Number => p.Value.GetRawText(),
                            _ => "",
                        };
                return "";
            }
            var id = Champ("ID_panier", "id", "panier", "cookie_panier");
            if (id.Length == 0) continue;
            var nb = int.TryParse(Champ("nb_notices", "nbnotices", "nb"), out var n) ? n : (int?)null;
            r.Add(new PanierMoccam(id, Champ("Description", "libelle", "nom"), Champ("date_creation", "date"), nb));
        }
        return r;
    }

    private static IEnumerable<JsonElement> Objets(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray())
                    foreach (var o in Objets(x)) yield return o;
                break;
            case JsonValueKind.Object:
                if (e.EnumerateObject().Any(p => p.Name.Contains("panier", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind != JsonValueKind.Array))
                    yield return e;
                else
                    foreach (var p in e.EnumerateObject())
                        foreach (var o in Objets(p.Value)) yield return o;
                break;
        }
    }

    /// <summary>
    /// Liens vers les fichiers de notices bibliographiques dans la réponse de ws_exporter_pan, par exemple
    /// {"nb_notices":2,"autorites":{"Notices autorites":"…/export1.pan"},"biblio":"…/export2.pan"} :
    /// les notices d'autorité (clé « autorites ») ne sont pas des livres et sont ignorées.
    /// </summary>
    public static List<Uri> LiensExport(string json, Uri adresse)
    {
        var liens = new List<Uri>();
        void Parcourir(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.String:
                    var s = e.GetString() ?? "";
                    if (s.StartsWith("http", StringComparison.OrdinalIgnoreCase) || s.Contains(".iso", StringComparison.OrdinalIgnoreCase)
                        || s.Contains(".php", StringComparison.OrdinalIgnoreCase) || s.Contains(".mrc", StringComparison.OrdinalIgnoreCase)
                        || s.Contains(".pan", StringComparison.OrdinalIgnoreCase))
                        if (Uri.TryCreate(adresse, s, out var u)) liens.Add(u);
                    break;
                case JsonValueKind.Array:
                    foreach (var x in e.EnumerateArray()) Parcourir(x);
                    break;
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject())
                        if (!p.Name.StartsWith("autorit", StringComparison.OrdinalIgnoreCase)) Parcourir(p.Value);
                    break;
            }
        }
        if (!string.IsNullOrWhiteSpace(json))
        {
            using var doc = JsonDocument.Parse(json);
            Parcourir(doc.RootElement);
        }
        return liens.Distinct().ToList();
    }
}

// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using BnfNouveautes.Core.Bnf;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.Core.Enrichissement;

/// <summary>
/// Livres venus d'autres catalogues que la BnF (Sudoc, imports de fichiers), gardés à part du catalogue BnF
/// pour survivre à ses mises à jour : fichier livres-externes.json.
/// </summary>
public sealed class LivresExternes
{
    public int Version { get; set; } = 1;

    /// <summary>Dernière découverte Sudoc complète.</summary>
    public DateTime? DerniereDecouverteSudoc { get; set; }

    /// <summary>Livres trouvés par la dernière découverte Sudoc (remplacés à chaque découverte).</summary>
    public List<Book> Sudoc { get; set; } = new();

    /// <summary>Livres importés depuis des fichiers (ex. export UNIMARC de Moccam), conservés d'un import à l'autre.</summary>
    public List<Book> Importes { get; set; } = new();

    /// <summary>
    /// Découverte Sudoc interrompue (application fermée, réseau coupé) : point de reprise et livres déjà trouvés.
    /// Ces livres sont affichés tout de suite ; la découverte reprend là où elle s'était arrêtée.
    /// </summary>
    public EtatDecouverte? SudocEnCours { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<Book> Tous => Sudoc.Concat(SudocEnCours?.Trouves ?? Enumerable.Empty<Book>()).Concat(Importes);
}

/// <summary>Avancement d'une découverte Sudoc : dernière tranche terminée et livres retenus jusque-là.</summary>
public sealed class EtatDecouverte
{
    /// <summary>Début de la découverte (une découverte trop ancienne est recommencée).</summary>
    public DateTime Debut { get; set; }

    /// <summary>Début de la fenêtre BnF utilisée (une autre fenêtre impose de recommencer).</summary>
    public DateTime Depuis { get; set; }

    /// <summary>Année et rang (dans <see cref="DecouverteSudoc.Tranches"/>) de la dernière tranche entièrement lue.</summary>
    public int Annee { get; set; }
    public int Tranche { get; set; } = -1;

    public int Requetes { get; set; }
    public int NoticesLues { get; set; }

    public List<Book> Trouves { get; set; } = new();
}

public sealed class StoreLivresExternes
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string Chemin { get; }

    public StoreLivresExternes(string? chemin = null) => Chemin = chemin ?? DossierDonnees.Fichier("livres-externes.json");

    public LivresExternes Charger()
    {
        if (!File.Exists(Chemin)) return new();
        try { return JsonSerializer.Deserialize<LivresExternes>(File.ReadAllText(Chemin), Options) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public void Enregistrer(LivresExternes livres)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Chemin)!);
        var temp = Chemin + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(livres, Options));
        File.Move(temp, Chemin, overwrite: true);
    }
}

/// <summary>Fusion des catalogues par EAN : la BnF prime, les autres sources n'ajoutent que les livres absents.</summary>
public static class FusionSources
{
    /// <summary>
    /// Liste affichée : les livres BnF, puis les livres externes dont l'EAN n'est ni à la BnF ni déjà ajouté
    /// (ordre de priorité : celui de <paramref name="externes"/>), du plus récent au plus ancien.
    /// Les livres externes sans EAN valide sont ignorés.
    /// </summary>
    public static List<Book> Fusionner(IReadOnlyList<Book> bnf, IEnumerable<Book> externes)
    {
        var vus = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in bnf)
        {
            var ean = ServiceEnrichissement.Ean(l);
            if (ean.Length > 0) vus.Add(ean);
        }
        var ajouts = new List<Book>();
        foreach (var l in externes)
        {
            var ean = ServiceEnrichissement.Ean(l);
            if (ean.Length > 0 && vus.Add(ean)) ajouts.Add(l);
        }
        return ajouts.Count == 0 ? bnf.ToList() : CatalogueUpdater.Trier(bnf.Concat(ajouts)).ToList();
    }
}

/// <param name="Fraction">Avancement de 0 à 1 (tranches d'ISBN parcourues, et position dans la tranche en cours).</param>
public sealed record ProgressionDecouverte(int Requetes, int NoticesLues, int Retenus, string Message, double Fraction = 0);

/// <summary>
/// Découverte de livres dans le Sudoc (SRU https://www.sudoc.abes.fr/cbs/sru/).
/// Le Sudoc refuse les recherches trop larges et ne sait pas trier par date de notice : on parcourt donc
/// les livres en français de l'année, tranche d'ISBN par tranche (978-2-0…, 978-2-1…, …, 979-10…),
/// puis on garde les notices créées depuis le début de la fenêtre BnF, absentes de la BnF.
/// </summary>
public sealed class DecouverteSudoc
{
    public const string UrlSru = "https://www.sudoc.abes.fr/cbs/sru/";

    /// <summary>Tranches d'ISBN de l'espace francophone parcourues (978-2-0… à 978-2-9…, et 979-10…).</summary>
    public static readonly string[] Tranches =
        Enumerable.Range(0, 10).Select(i => $"9782{i}").Append("97910").ToArray();

    private readonly HttpClient _http;

    public int TaillePage { get; init; } = 200;
    public TimeSpan PauseEntreAppels { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Plafond de livres ajoutés (les plus récents d'abord).</summary>
    public int Plafond { get; init; } = PlafondParDefaut;

    public const int PlafondParDefaut = 5000;

    public DecouverteSudoc(HttpClient http) => _http = http;

    private static readonly System.Globalization.CultureInfo Fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Tranche d'ISBN lisible : « 97820 » → « 978-2-0… », « 97910 » → « 979-10… ».</summary>
    public static string AfficherTranche(string tranche) =>
        tranche.StartsWith("9782", StringComparison.Ordinal) ? $"978-2-{tranche[4..]}…" : $"{tranche[..3]}-{tranche[3..]}…";

    public static string Requete(int annee, string tranche) =>
        $"apu={annee} and tdo=b and lan=fre and isb={tranche}*";

    public static string Url(string requete, int debut, int nombre) =>
        $"{UrlSru}?operation=searchRetrieve&version=1.1&recordSchema=unimarc&maximumRecords={nombre}&startRecord={debut}&query={Uri.EscapeDataString(requete)}";

    /// <summary>Lit une page SRU du Sudoc : nombre total et livres (notices illisibles ignorées).</summary>
    public static (int Total, List<Book> Livres) LirePage(string xml)
    {
        var racine = SudocClient.Charger(xml);
        var message = racine.Descendants().FirstOrDefault(e => e.Name.LocalName == "diagnostics")?
            .Descendants().FirstOrDefault(e => e.Name.LocalName == "message")?.Value;
        int.TryParse(racine.Elements().FirstOrDefault(e => e.Name.LocalName == "numberOfRecords")?.Value, out var total);
        if (message != null && total == 0 && !message.Contains("out of range", StringComparison.OrdinalIgnoreCase))
            throw new BnfApiException($"Sudoc : {message}");

        var livres = new List<Book>();
        foreach (var rec in racine.Descendants().Where(e => e.Name.LocalName == "recordData"))
        {
            var notice = rec.Elements().FirstOrDefault(e => e.Name.LocalName == "record");
            if (notice == null) continue;
            try { livres.Add(SudocClient.LireLivre(notice)); }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { /* notice défectueuse */ }
        }
        return (total, livres);
    }

    /// <summary>Livres à retenir : en français, EAN valide, notice créée depuis <paramref name="depuis"/>, absents de <paramref name="eansConnus"/>.</summary>
    public static bool ARetenir(Book l, DateTime depuis, ISet<string> eansConnus) =>
        l.EstEnFrancais && l.DateNotice is { } d && d >= depuis
        && ServiceEnrichissement.Ean(l) is { Length: > 0 } ean && !eansConnus.Contains(ean);

    /// <summary>
    /// Parcourt le Sudoc et renvoie les livres à ajouter (au plus <see cref="Plafond"/>, les plus récents).
    /// <paramref name="depuis"/> : début de la fenêtre (date de la plus ancienne notice BnF du catalogue).
    /// </summary>
    /// <param name="reprise">Découverte interrompue à reprendre (même fenêtre <paramref name="depuis"/>), ou null.</param>
    /// <param name="apresTranche">Appelé après chaque tranche terminée, pour enregistrer l'avancement et afficher les livres déjà trouvés.</param>
    public async Task<List<Book>> DecouvrirAsync(DateTime depuis, ISet<string> eansBnf, DateTime aujourdhui,
        IProgress<ProgressionDecouverte>? progression = null, CancellationToken ct = default,
        EtatDecouverte? reprise = null, Action<EtatDecouverte>? apresTranche = null)
    {
        var parEan = new Dictionary<string, Book>(StringComparer.Ordinal);
        int requetes = 0, lues = 0;
        int anneeDepart = aujourdhui.Year, trancheDepart = 0;
        var debutDecouverte = DateTime.Now;
        if (reprise != null && reprise.Depuis == depuis && reprise.Annee <= aujourdhui.Year && reprise.Annee >= depuis.Year)
        {
            foreach (var l in reprise.Trouves.Where(l => ARetenir(l, depuis, eansBnf)))
                parEan.TryAdd(ServiceEnrichissement.Ean(l), l);
            requetes = reprise.Requetes;
            lues = reprise.NoticesLues;
            debutDecouverte = reprise.Debut;
            anneeDepart = reprise.Annee;
            trancheDepart = reprise.Tranche + 1;
            if (trancheDepart >= Tranches.Length) { anneeDepart--; trancheDepart = 0; }
        }
        double nombreTranches = Math.Max(1, (aujourdhui.Year - depuis.Year + 1) * Tranches.Length);
        var avancement = new Avancement("Sudoc", ((aujourdhui.Year - anneeDepart) * Tranches.Length + trancheDepart) / nombreTranches);
        for (int annee = anneeDepart; annee >= depuis.Year; annee--)
        {
            for (int t = annee == anneeDepart ? trancheDepart : 0; t < Tranches.Length; t++)
            {
                var tranche = Tranches[t];
                var requete = Requete(annee, tranche);
                for (int debut = 1; ; debut += TaillePage)
                {
                    var xml = await GetAsync(Url(requete, debut, TaillePage), ct).ConfigureAwait(false);
                    requetes++;
                    var (total, livres) = LirePage(xml);
                    lues += livres.Count;
                    foreach (var l in livres.Where(l => ARetenir(l, depuis, eansBnf)))
                        parEan.TryAdd(ServiceEnrichissement.Ean(l), l);
                    var dansTranche = total > 0 ? Math.Min(1.0, (debut - 1 + TaillePage) / (double)total) : 1.0;
                    var fraction = Math.Clamp(((aujourdhui.Year - annee) * Tranches.Length + t + dansTranche) / nombreTranches, 0, 1);
                    progression?.Report(new(requetes, lues, parEan.Count,
                        avancement.Message(fraction,
                            $"{lues.ToString("N0", Fr)} notices lues · livres de {annee}, ISBN {AfficherTranche(tranche)}"),
                        fraction));
                    if (livres.Count == 0 || debut + TaillePage > total) break;
                    await Task.Delay(PauseEntreAppels, ct).ConfigureAwait(false);
                }
                apresTranche?.Invoke(new EtatDecouverte
                {
                    Debut = debutDecouverte, Depuis = depuis, Annee = annee, Tranche = t,
                    Requetes = requetes, NoticesLues = lues,
                    Trouves = CatalogueUpdater.Trier(parEan.Values).Take(Plafond).ToList(),
                });
            }
        }
        return CatalogueUpdater.Trier(parEan.Values).Take(Plafond).ToList();
    }

    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        Exception? derniere = null;
        for (int tentative = 1; tentative <= 3; tentative++)
        {
            try
            {
                using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500)
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
                resp.EnsureSuccessStatusCode();
                var octets = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                return System.Text.Encoding.UTF8.GetString(octets);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                derniere = ex;
                await Task.Delay(TimeSpan.FromSeconds(5 * tentative), ct).ConfigureAwait(false);
            }
        }
        throw new BnfApiException($"Impossible de joindre le Sudoc ({derniere?.Message}).", derniere);
    }
}

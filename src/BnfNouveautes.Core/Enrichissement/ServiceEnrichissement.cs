// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Encodings.Web;
using System.Text.Json;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.Core.Enrichissement;

/// <summary>Fichier enrichissements.json : compléments Sudoc / Google Books par EAN.</summary>
public sealed class ComplementsEnregistres
{
    public int Version { get; set; } = 1;
    public List<Complement> Complements { get; set; } = new();
}

/// <summary>Stockage JSON des compléments (pas de base SQL), écrit de façon atomique.</summary>
public sealed class StoreComplements
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string Chemin { get; }

    public StoreComplements(string? chemin = null) => Chemin = chemin ?? DossierDonnees.Fichier("enrichissements.json");

    public Dictionary<string, Complement> Charger()
    {
        if (!File.Exists(Chemin)) return new(StringComparer.Ordinal);
        try
        {
            var lu = JsonSerializer.Deserialize<ComplementsEnregistres>(File.ReadAllText(Chemin), Options);
            return (lu?.Complements ?? new()).Where(c => c.Ean.Length > 0)
                .GroupBy(c => c.Ean).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new(StringComparer.Ordinal); // fichier abîmé : on repart de zéro (les compléments seront recherchés à nouveau)
        }
    }

    public void Enregistrer(IEnumerable<Complement> complements)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Chemin)!);
        var temp = Chemin + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new ComplementsEnregistres { Complements = complements.ToList() }, Options));
        File.Move(temp, Chemin, overwrite: true);
    }
}

/// <summary>
/// Cherche les compléments d'un livre dans le Sudoc puis dans Google Books, selon les délais de revérification :
/// Sudoc trouvé → 30 jours (nombre de bibliothèques), absent → 14 jours ; Google trouvé → 90 jours, absent → 14 jours ;
/// erreur ou quota → dès que la source est de nouveau disponible.
/// </summary>
public sealed class ServiceEnrichissement
{
    public static readonly TimeSpan RevoirSudocTrouve = TimeSpan.FromDays(30);
    public static readonly TimeSpan RevoirAbsent = TimeSpan.FromDays(14);
    public static readonly TimeSpan RevoirGoogleTrouve = TimeSpan.FromDays(90);
    public static readonly TimeSpan RevoirErreur = TimeSpan.FromHours(1);

    private readonly Func<string, CancellationToken, Task<DonneesSource>>? _sudoc;
    private readonly Func<string, CancellationToken, Task<DonneesSource>>? _google;
    private readonly Dictionary<string, Complement> _complements;
    private readonly object _verrou = new();

    public Func<DateTime> Maintenant { get; init; } = () => DateTime.Now;

    /// <summary>
    /// Vrai tant qu'une source est en pause (quota Google dépassé…) : elle n'est alors pas consultée,
    /// pour ne pas marquer en erreur tout le catalogue à chaque passage.
    /// </summary>
    public Func<string, bool> EnPause { get; init; } = _ => false;

    /// <param name="sudoc">Recherche Sudoc par EAN (null : source désactivée).</param>
    /// <param name="google">Recherche Google Books par EAN (null : source désactivée).</param>
    public ServiceEnrichissement(Dictionary<string, Complement> complements,
        Func<string, CancellationToken, Task<DonneesSource>>? sudoc,
        Func<string, CancellationToken, Task<DonneesSource>>? google)
    {
        _complements = complements;
        _sudoc = sudoc;
        _google = google;
    }

    public static ServiceEnrichissement Creer(Dictionary<string, Complement> complements, SudocClient? sudoc, GoogleBooksClient? google) =>
        new(complements, sudoc == null ? null : sudoc.ChercherAsync, google == null ? null : google.ChercherAsync);

    /// <summary>Copie des compléments, pour l'enregistrement.</summary>
    public List<Complement> Tous()
    {
        lock (_verrou) return _complements.Values.ToList();
    }

    public Complement? Obtenir(string ean)
    {
        lock (_verrou) return _complements.GetValueOrDefault(ean);
    }

    /// <summary>EAN utilisable : 13 chiffres commençant par 978 ou 979.</summary>
    public static string Ean(Book livre)
    {
        var brut = livre.Ean.Length > 0 ? livre.Ean : livre.Isbn;
        var chiffres = new string(brut.Where(char.IsDigit).ToArray());
        return chiffres.Length == 13 && (chiffres.StartsWith("978") || chiffres.StartsWith("979")) ? chiffres : "";
    }

    /// <summary>Vrai si une des sources doit être (re)consultée pour ce livre.</summary>
    public bool AConsulter(Book livre)
    {
        var ean = Ean(livre);
        if (ean.Length == 0) return false;
        var c = Obtenir(ean);
        return (_sudoc != null && livre.OrigineEffective != Sources.Sudoc && !EnPause(Sources.Sudoc) && Echu(c?.Sudoc, RevoirSudocTrouve))
            || (_google != null && !EnPause(Sources.GoogleBooks) && Echu(c?.Google, RevoirGoogleTrouve));
    }

    private bool Echu(DonneesSource? d, TimeSpan revoirTrouve)
    {
        if (d?.Date is not { } date || d.Statut == StatutRecherche.NonCherche) return true;
        var delai = d.Statut switch
        {
            StatutRecherche.Trouve => revoirTrouve,
            StatutRecherche.Absent => RevoirAbsent,
            _ => RevoirErreur,
        };
        return Maintenant() - date >= delai;
    }

    /// <summary>
    /// Consulte les sources échues pour ce livre et renvoie son complément (null sans EAN).
    /// Une source indisponible (quota, panne) est notée « erreur » sans bloquer l'autre.
    /// </summary>
    public async Task<Complement?> EnrichirAsync(Book livre, CancellationToken ct = default)
    {
        var ean = Ean(livre);
        if (ean.Length == 0) return null;
        Complement c;
        lock (_verrou)
        {
            if (!_complements.TryGetValue(ean, out c!))
                _complements[ean] = c = new Complement { Ean = ean };
        }

        // Un livre découvert dans le Sudoc a déjà sa notice Sudoc complète.
        if (_sudoc != null && livre.OrigineEffective != Sources.Sudoc && !EnPause(Sources.Sudoc) && Echu(c.Sudoc, RevoirSudocTrouve))
            c.Sudoc = await ConsulterAsync(_sudoc, ean, c.Sudoc, ct).ConfigureAwait(false);
        if (_google != null && !EnPause(Sources.GoogleBooks) && Echu(c.Google, RevoirGoogleTrouve))
            c.Google = await ConsulterAsync(_google, ean, c.Google, ct).ConfigureAwait(false);
        return c;
    }

    private async Task<DonneesSource> ConsulterAsync(Func<string, CancellationToken, Task<DonneesSource>> source, string ean,
        DonneesSource? precedent, CancellationToken ct)
    {
        try
        {
            var d = await source(ean, ct).ConfigureAwait(false);
            d.Date = Maintenant();
            return d;
        }
        catch (Exception ex) when (ex is SourceIndisponibleException or HttpRequestException or System.Xml.XmlException or JsonException)
        {
            // On garde les données déjà connues : seule la date et l'erreur changent (nouvel essai dans une heure).
            if (precedent is { Statut: StatutRecherche.Trouve })
            {
                precedent.Erreur = ex.Message;
                return precedent;
            }
            return new DonneesSource { Statut = StatutRecherche.Erreur, Date = Maintenant(), Erreur = ex.Message };
        }
    }

    /// <summary>
    /// Complète les livres avec des notices importées (fichier UNIMARC, Moccam) : les données sont gardées
    /// par EAN et ne remplissent que les champs vides de la notice d'origine. Renvoie le nombre de livres complétés.
    /// </summary>
    public int AjouterNotices(IEnumerable<Book> notices, Func<Book, DonneesSource> lire)
    {
        int n = 0;
        lock (_verrou)
        {
            foreach (var notice in notices)
            {
                var ean = Ean(notice);
                if (ean.Length == 0) continue;
                if (!_complements.TryGetValue(ean, out var c)) _complements[ean] = c = new Complement { Ean = ean };
                c.Moccam = lire(notice);
                n++;
            }
        }
        return n;
    }
}
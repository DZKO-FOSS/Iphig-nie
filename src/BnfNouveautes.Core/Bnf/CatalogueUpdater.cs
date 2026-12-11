// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.Core.Bnf;

/// <summary>
/// Texte d'avancement commun aux chargements (BnF, Sudoc) : « Source · 12 % · détail · environ 9 min restante(s) ».
/// Le temps restant suit la vitesse observée depuis le début (ou la reprise) du chargement.
/// </summary>
public sealed class Avancement
{
    private readonly string _source;
    private readonly double _depart;
    private readonly Stopwatch _chrono = Stopwatch.StartNew();

    /// <param name="depart">Avancement au démarrage (une reprise ne part pas de zéro).</param>
    public Avancement(string source, double depart = 0)
    {
        _source = source;
        _depart = Math.Clamp(depart, 0, 1);
    }

    public string Message(double fraction, string detail)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        return $"{_source} · {Math.Floor(fraction * 100)} % · {detail}{Reste(fraction)}";
    }

    private string Reste(double fraction)
    {
        var fait = fraction - _depart;
        var ecoule = _chrono.Elapsed.TotalSeconds;
        if (fait < 0.01 || ecoule < 10 || fraction >= 1) return "";
        var secondes = (1 - fraction) * ecoule / fait;
        return secondes < 60 ? " · moins d'une minute restante" : $" · environ {Math.Ceiling(secondes / 60)} min restante(s)";
    }
}

public sealed record ProgressionMiseAJour(int LivresRecuperes, int Objectif, DateTime FenetreDu, DateTime FenetreAu, string Message);

/// <summary>Résultat d'une mise à jour : la nouvelle liste, et comment elle a été obtenue.</summary>
/// <param name="Complete">Vrai pour un rechargement complet, faux pour une mise à jour incrémentale.</param>
/// <param name="NoticesRecues">Notices reçues de la BnF.</param>
/// <param name="Raison">Pourquoi un rechargement complet a été fait (null sinon).</param>
public sealed record ResultatMiseAJour(List<Book> Livres, bool Complete, int NoticesRecues, TimeSpan Duree, string? Raison = null);

/// <summary>
/// Construit la liste des N derniers livres de la Bibliographie nationale française.
/// L'API SRU de la BnF ne sait pas trier par date : on remonte donc le temps par fenêtres
/// de dates de création de notice jusqu'à avoir assez de livres, puis on trie localement.
/// Au lancement, une mise à jour incrémentale (notices modifiées depuis la dernière fois) suffit.
/// </summary>
public sealed class CatalogueUpdater
{
    /// <summary>Nombre de livres visibles par défaut gardés dans le catalogue local.</summary>
    public const int ObjectifParDefaut = 10_000;

    /// <summary>Au-delà de ce nombre de notices modifiées, un rechargement complet est plus simple.</summary>
    public const int SeuilIncremental = 5000;

    /// <summary>Marge de sécurité de la mise à jour incrémentale (notices indexées en retard).</summary>
    public const int JoursMarge = 2;

    private readonly ISourceNotices _source;

    /// <summary>Nombre de livres visibles par défaut à obtenir.</summary>
    public int Objectif { get; init; } = ObjectifParDefaut;

    /// <summary>
    /// Livres qui comptent pour l'objectif. Par défaut : ni guide touristique, ni langue étrangère.
    /// Les autres livres de la même période sont conservés (masqués dans l'interface).
    /// </summary>
    public Func<Book, bool> CompteDansObjectif { get; init; } = l => l.VisibleParDefaut;
    public int JoursParFenetre { get; init; } = 14;

    /// <summary>On ne remonte pas plus loin que 3 ans.</summary>
    public int JoursMaximum { get; init; } = 3 * 365 + 1;

    /// <summary>Date du jour (injectable pour les tests).</summary>
    public Func<DateTime> Aujourdhui { get; init; } = () => DateTime.Today;

    public CatalogueUpdater(ISourceNotices source) => _source = source;

    // ---------- Rechargement complet ----------

    /// <param name="reprise">Catalogue d'un rechargement interrompu (<see cref="CatalogueLocal.RechargementEnCours"/>) à reprendre, ou null.</param>
    /// <param name="apresFenetre">
    /// Appelé après chaque fenêtre de dates : point de reprise et livres reçus jusque-là (déjà triés et sélectionnés),
    /// pour enregistrer l'avancement et afficher les livres au fur et à mesure.
    /// </param>
    public async Task<List<Book>> RecupererDerniersLivresAsync(IProgress<ProgressionMiseAJour>? progression = null, CancellationToken ct = default,
        CatalogueLocal? reprise = null, Action<EtatRechargement, List<Book>>? apresFenetre = null)
    {
        var parArk = new Dictionary<string, Book>(StringComparer.Ordinal);
        int utiles = 0;
        var fin = Aujourdhui().Date.AddDays(1);
        var limite = fin.AddDays(-JoursMaximum);
        var debutRechargement = DateTime.Now;

        if (reprise?.RechargementEnCours is { } etat && etat.ProchaineFin < fin && etat.ProchaineFin > limite)
        {
            // Livres déjà reçus (les plus anciens de la base précédente seront relus).
            foreach (var l in reprise.Livres.Where(l => l.DateNotice is { } d && d >= etat.ProchaineFin))
            {
                parArk[Cle(l)] = l;
                if (CompteDansObjectif(l)) utiles++;
            }
            fin = etat.ProchaineFin;
            debutRechargement = etat.Debut;
        }

        var avancement = new Avancement("BnF", Math.Min(1.0, utiles / (double)Objectif));
        while (utiles < Objectif && fin > limite)
        {
            var debut = fin.AddDays(-JoursParFenetre);
            var requete = BnfSruClient.RequeteNouveautes(debut, fin);
            string Message() => avancement.Message(utiles / (double)Objectif,
                $"{Nombre(Math.Min(utiles, Objectif))} / {Nombre(Objectif)} livres · notices du {debut:dd/MM/yyyy} au {fin.AddDays(-1):dd/MM/yyyy}");
            progression?.Report(new(utiles, Objectif, debut, fin, Message()));

            await foreach (var page in _source.ParcourirAsync(requete, ct).ConfigureAwait(false))
            {
                foreach (var livre in page.Livres)
                {
                    var cle = Cle(livre);
                    if (parArk.TryGetValue(cle, out var ancien) && CompteDansObjectif(ancien)) utiles--;
                    parArk[cle] = livre;
                    if (CompteDansObjectif(livre)) utiles++;
                }
                progression?.Report(new(utiles, Objectif, debut, fin, Message()));
            }
            fin = debut;
            apresFenetre?.Invoke(new EtatRechargement { Debut = debutRechargement, ProchaineFin = fin },
                Selectionner(Trier(parArk.Values), Objectif, CompteDansObjectif));
        }

        return Selectionner(Trier(parArk.Values), Objectif, CompteDansObjectif);
    }

    private static string Nombre(int n) => n.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));

    // ---------- Mise à jour au lancement ----------

    /// <summary>
    /// Pourquoi le catalogue local ne peut pas être mis à jour de façon incrémentale (null s'il le peut) :
    /// absent, sans date de mise à jour, construit pour un objectif plus petit, ou trop ancien.
    /// </summary>
    public string? RaisonRechargementComplet(CatalogueLocal? local)
    {
        if (local == null || local.Livres.Count == 0) return "pas de catalogue local";
        if (local.RechargementEnCours != null) return "reprise du rechargement interrompu";
        if (local.DerniereMiseAJour == null) return "date de dernière mise à jour inconnue";
        if (local.Objectif < Objectif) return $"catalogue construit pour {Nombre(local.Objectif)} livres";
        if (local.DerniereMiseAJour.Value.Date < Aujourdhui().Date.AddDays(-JoursMaximum)) return "catalogue trop ancien";
        return null;
    }

    /// <summary>
    /// Met le catalogue local à jour : de façon incrémentale (notices créées ou modifiées depuis la dernière
    /// mise à jour, moins <see cref="JoursMarge"/> jours) si possible, sinon par un rechargement complet.
    /// </summary>
    /// <param name="apresFenetre">Voir <see cref="RecupererDerniersLivresAsync"/> (rechargement complet seulement).</param>
    public async Task<ResultatMiseAJour> MettreAJourAsync(CatalogueLocal? local, IProgress<ProgressionMiseAJour>? progression = null,
        CancellationToken ct = default, Action<EtatRechargement, List<Book>>? apresFenetre = null)
    {
        var chrono = Stopwatch.StartNew();
        var raison = RaisonRechargementComplet(local);
        if (raison == null)
        {
            var depuis = local!.DerniereMiseAJour!.Value.Date.AddDays(-JoursMarge);
            var (nouveaux, trop) = await ModifieesAsync(depuis, progression, ct).ConfigureAwait(false);
            if (trop == null)
                return new(Fusionner(local.Livres, nouveaux, Objectif, CompteDansObjectif), false, nouveaux.Count, chrono.Elapsed);
            raison = trop;
        }

        var reprise = local?.RechargementEnCours != null ? local : null;
        var livres = await RecupererDerniersLivresAsync(progression, ct, reprise, apresFenetre).ConfigureAwait(false);
        if (reprise != null)
        {
            // Reprise : les fenêtres lues avant l'interruption ne voient pas les notices créées ou modifiées depuis.
            var depuis = reprise.RechargementEnCours!.Debut.Date.AddDays(-JoursMarge);
            var (modifiees, _) = await ModifieesAsync(depuis, progression, ct).ConfigureAwait(false);
            livres = Fusionner(livres, modifiees, Objectif, CompteDansObjectif);
        }
        return new(livres, true, livres.Count, chrono.Elapsed, raison);
    }

    /// <summary>
    /// Notices créées ou modifiées depuis <paramref name="depuis"/> ; au-delà de <see cref="SeuilIncremental"/>,
    /// s'arrête et renvoie la raison (un rechargement complet est alors plus simple).
    /// </summary>
    private async Task<(List<Book> Livres, string? Trop)> ModifieesAsync(DateTime depuis, IProgress<ProgressionMiseAJour>? progression, CancellationToken ct)
    {
        var nouveaux = new List<Book>();
        var avancement = new Avancement("BnF");
        await foreach (var page in _source.ParcourirAsync(BnfSruClient.RequeteModifiees(depuis), ct).ConfigureAwait(false))
        {
            var total = page.NombreTotal;
            if (total > SeuilIncremental)
                return (nouveaux, $"{Nombre(total)} notices modifiées depuis le {depuis:dd/MM/yyyy}");
            nouveaux.AddRange(page.Livres);
            progression?.Report(new(nouveaux.Count, Math.Max(total, 1), depuis, Aujourdhui(),
                avancement.Message(nouveaux.Count / (double)Math.Max(total, 1),
                    $"mise à jour : {Nombre(nouveaux.Count)} / {Nombre(total)} notices modifiées depuis le {depuis:dd/MM/yyyy}")));
        }
        return (nouveaux, null);
    }

    /// <summary>
    /// Ajoute ou remplace (même ARK) les notices reçues, retrie du plus récent au plus ancien
    /// et garde <paramref name="objectif"/> livres qui comptent (les masqués de la période restent).
    /// </summary>
    public static List<Book> Fusionner(IEnumerable<Book> existants, IEnumerable<Book> nouveaux, int objectif, Func<Book, bool> compte)
    {
        var parArk = new Dictionary<string, Book>(StringComparer.Ordinal);
        foreach (var l in existants) parArk[Cle(l)] = l;
        foreach (var l in nouveaux) parArk[Cle(l)] = l;
        return Selectionner(Trier(parArk.Values), objectif, compte);
    }

    private static string Cle(Book l) => string.IsNullOrEmpty(l.Ark) ? l.RecordId : l.Ark;

    /// <summary>
    /// Garde les livres les plus récents jusqu'à atteindre <paramref name="objectif"/> livres qui comptent ;
    /// les livres masqués de la même période sont conservés.
    /// </summary>
    public static List<Book> Selectionner(IEnumerable<Book> tries, int objectif, Func<Book, bool> compte)
    {
        var resultat = new List<Book>();
        int n = 0;
        foreach (var l in tries)
        {
            if (n >= objectif) break;
            resultat.Add(l);
            if (compte(l)) n++;
        }
        return resultat;
    }

    /// <summary>Du plus récent au plus ancien : date de notice, puis numéro de notice.</summary>
    public static IEnumerable<Book> Trier(IEnumerable<Book> livres) =>
        livres.OrderByDescending(l => l.DateNotice ?? DateTime.MinValue)
              .ThenByDescending(l => l.RecordId, StringComparer.Ordinal);
}

// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.Core.Bnf;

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

    public async Task<List<Book>> RecupererDerniersLivresAsync(IProgress<ProgressionMiseAJour>? progression = null, CancellationToken ct = default)
    {
        var parArk = new Dictionary<string, Book>(StringComparer.Ordinal);
        int utiles = 0;
        var fin = Aujourdhui().Date.AddDays(1);
        var limite = fin.AddDays(-JoursMaximum);
        var chrono = Stopwatch.StartNew();

        while (utiles < Objectif && fin > limite)
        {
            var debut = fin.AddDays(-JoursParFenetre);
            var requete = BnfSruClient.RequeteNouveautes(debut, fin);
            progression?.Report(new(utiles, Objectif, debut, fin,
                $"{Nombre(Math.Min(utiles, Objectif))} / {Nombre(Objectif)} livres · notices du {debut:dd/MM/yyyy} au {fin.AddDays(-1):dd/MM/yyyy}…{Reste(utiles, chrono.Elapsed)}"));

            await foreach (var page in _source.ParcourirAsync(requete, ct).ConfigureAwait(false))
            {
                foreach (var livre in page.Livres)
                {
                    var cle = Cle(livre);
                    if (parArk.TryGetValue(cle, out var ancien) && CompteDansObjectif(ancien)) utiles--;
                    parArk[cle] = livre;
                    if (CompteDansObjectif(livre)) utiles++;
                }
                progression?.Report(new(utiles, Objectif, debut, fin,
                    $"{Nombre(Math.Min(utiles, Objectif))} / {Nombre(Objectif)} livres · notices du {debut:dd/MM/yyyy} au {fin.AddDays(-1):dd/MM/yyyy}{Reste(utiles, chrono.Elapsed)}"));
            }
            fin = debut;
        }

        return Selectionner(Trier(parArk.Values), Objectif, CompteDansObjectif);
    }

    /// <summary>Estimation du temps restant, d'après la vitesse observée.</summary>
    private string Reste(int utiles, TimeSpan ecoule)
    {
        if (utiles < 200 || ecoule.TotalSeconds < 5 || utiles >= Objectif) return "";
        var secondes = (Objectif - utiles) / (utiles / ecoule.TotalSeconds);
        return secondes < 60 ? " · moins d'une minute restante" : $" · environ {Math.Ceiling(secondes / 60)} min restante(s)";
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
        if (local.DerniereMiseAJour == null) return "date de dernière mise à jour inconnue";
        if (local.Objectif < Objectif) return $"catalogue construit pour {Nombre(local.Objectif)} livres";
        if (local.DerniereMiseAJour.Value.Date < Aujourdhui().Date.AddDays(-JoursMaximum)) return "catalogue trop ancien";
        return null;
    }

    /// <summary>
    /// Met le catalogue local à jour : de façon incrémentale (notices créées ou modifiées depuis la dernière
    /// mise à jour, moins <see cref="JoursMarge"/> jours) si possible, sinon par un rechargement complet.
    /// </summary>
    public async Task<ResultatMiseAJour> MettreAJourAsync(CatalogueLocal? local, IProgress<ProgressionMiseAJour>? progression = null,
        CancellationToken ct = default)
    {
        var chrono = Stopwatch.StartNew();
        var raison = RaisonRechargementComplet(local);
        if (raison == null)
        {
            var depuis = local!.DerniereMiseAJour!.Value.Date.AddDays(-JoursMarge);
            var nouveaux = new List<Book>();
            int total = 0;
            await foreach (var page in _source.ParcourirAsync(BnfSruClient.RequeteModifiees(depuis), ct).ConfigureAwait(false))
            {
                total = page.NombreTotal;
                if (total > SeuilIncremental)
                {
                    raison = $"{Nombre(total)} notices modifiées depuis le {depuis:dd/MM/yyyy}";
                    break;
                }
                nouveaux.AddRange(page.Livres);
                progression?.Report(new(nouveaux.Count, Math.Max(total, 1), depuis, Aujourdhui(),
                    $"Mise à jour : {Nombre(nouveaux.Count)} / {Nombre(total)} notices modifiées depuis le {depuis:dd/MM/yyyy}"));
            }
            if (raison == null)
                return new(Fusionner(local.Livres, nouveaux, Objectif, CompteDansObjectif), false, nouveaux.Count, chrono.Elapsed);
        }

        var livres = await RecupererDerniersLivresAsync(progression, ct).ConfigureAwait(false);
        return new(livres, true, livres.Count, chrono.Elapsed, raison);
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

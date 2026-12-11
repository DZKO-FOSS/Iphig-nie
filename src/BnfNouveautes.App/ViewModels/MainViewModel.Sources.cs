// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using BnfNouveautes.Core.Enrichissement;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.App.ViewModels;

/// <summary>Case à cocher du filtre « Source » (BnF, Sudoc, Moccam…), avec le nombre de livres.</summary>
public sealed class OptionSource : ObservableObject
{
    private readonly Action _changement;
    public string Nom { get; }
    public int Nombre { get; }
    public string Affichage => $"{Nom} ({Nombre:N0})";

    private bool _coche = true;
    public bool Coche { get => _coche; set { if (Set(ref _coche, value)) _changement(); } }

    public OptionSource(string nom, int nombre, bool coche, Action changement)
    {
        Nom = nom;
        Nombre = nombre;
        _coche = coche;
        _changement = changement;
    }
}

/// <summary>Sources externes : découverte de livres dans le Sudoc et compléments Sudoc / Google Books, en tâche de fond.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Une découverte Sudoc complète au plus une fois par semaine (sauf « Forcer la mise à jour »).</summary>
    private static readonly TimeSpan IntervalleDecouverte = TimeSpan.FromDays(7);

    private readonly StoreLivresExternes _storeExternes = new();
    private LivresExternes _externes = new();
    private readonly StoreComplements _storeComplements = new();
    private readonly SudocClient _sudoc = new();
    private GoogleBooksClient _google = new();
    private ServiceEnrichissement? _serviceCree;
    private CancellationTokenSource? _ctsSources;
    private Task _tacheSources = Task.CompletedTask;
    private Book? _prioritaire;
    private readonly SemaphoreSlim _reveil = new(0);

    /// <summary>Compléments par EAN (chargés une fois, enregistrés régulièrement et à la fermeture).</summary>
    private ServiceEnrichissement _service => _serviceCree ??= new ServiceEnrichissement(
        _storeComplements.Charger(),
        (ean, ct) => _sudoc.ChercherAsync(ean, ct),
        (ean, ct) => _google.ChercherAsync(ean, ct))
    {
        // Source en pause (quota Google du jour, Sudoc surchargé) : on ne la consulte pas, on y revient après la pause.
        EnPause = source => source == Sources.Sudoc ? _sudoc.Limiteur.EnPause : source == Sources.GoogleBooks && _google.Limiteur.EnPause,
    };

    public ObservableCollection<OptionSource> SourcesFiltre { get; } = new();

    /// <summary>Le filtre « Source » n'est utile que si plusieurs origines sont présentes.</summary>
    public bool PlusieursSources => SourcesFiltre.Count > 1;

    private string _etatSources = "";
    /// <summary>Avancement discret des sources externes, affiché dans la barre d'état.</summary>
    public string EtatSources { get => _etatSources; set => Set(ref _etatSources, value); }

    /// <summary>Remplace la clé Google Books (fenêtre Connexions) ; vide : sans clé.</summary>
    public void ChangerCleGoogle(string? cle)
    {
        _google = new GoogleBooksClient(cle) { Limiteur = GoogleBooksClient.LimiteurPartage };
        // Le quota dépassé était celui de l'accès anonyme : avec une clé, on peut réessayer tout de suite.
        if (_google.AvecCle) GoogleBooksClient.LimiteurPartage.Reprendre();
        Couvertures.CouvertureImage.DefinirCleGoogle(string.IsNullOrWhiteSpace(cle) ? Environment.GetEnvironmentVariable(GoogleBooksClient.VariableCle) : cle);
        OnPropertyChanged(nameof(CleGooglePresente));
        _reveil.Release();
    }

    /// <summary>Vrai si une clé Google Books est utilisée.</summary>
    public bool CleGooglePresente => _google.AvecCle;

    private void RafraichirSources()
    {
        var decoches = SourcesFiltre.Where(s => !s.Coche).Select(s => s.Nom).ToHashSet();
        SourcesFiltre.Clear();
        foreach (var g in _tous.GroupBy(l => l.OrigineEffective).OrderBy(g => g.Key == Sources.Bnf ? 0 : 1).ThenBy(g => g.Key))
            SourcesFiltre.Add(new OptionSource(g.Key, g.Count(), !decoches.Contains(g.Key), Relancer));
        OnPropertyChanged(nameof(PlusieursSources));
    }

    private bool SourceAffichee(Book l)
    {
        if (SourcesFiltre.Count <= 1) return true;
        var origine = l.OrigineEffective;
        foreach (var s in SourcesFiltre)
            if (s.Nom == origine) return s.Coche;
        return true;
    }

    /// <summary>Le livre sélectionné passe en tête de la file des compléments.</summary>
    partial void SelectionChangee(Book? livre)
    {
        if (livre == null || !_service.AConsulter(livre)) return;
        _prioritaire = livre;
        _reveil.Release();
    }

    /// <summary>
    /// Lance (ou relance) la tâche de fond : découverte Sudoc si elle date de plus d'une semaine
    /// (ou si <paramref name="decouvrir"/>), puis compléments, livre sélectionné d'abord, puis la liste affichée, puis le reste.
    /// </summary>
    private void DemarrerSourcesExternes(bool decouvrir)
    {
        // Tâche en cours et non annulée : rien à faire (sauf nouvelle découverte demandée).
        if (!_tacheSources.IsCompleted && _ctsSources is { IsCancellationRequested: false })
        {
            // Nouvelle liste (BnF chargée pendant la découverte) : les compléments reprennent sans attendre.
            if (!decouvrir) { _reveil.Release(); return; }
            ArreterSourcesExternes();
        }
        _ctsSources = new CancellationTokenSource();
        var ct = _ctsSources.Token;
        _tacheSources = BouclerAsync(decouvrir, ct);
    }

    private void ArreterSourcesExternes()
    {
        _ctsSources?.Cancel();
        EtatSources = "";
    }

    /// <summary>À la fermeture : arrête la tâche de fond et enregistre les compléments.</summary>
    public void Fermer()
    {
        ArreterSourcesExternes();
        EnregistrerComplements();
    }

    private void EnregistrerComplements()
    {
        if (_serviceCree == null) return;
        try { _storeComplements.Enregistrer(_service.Tous()); }
        catch (Exception ex) { DossierDonnees.Journaliser($"Compléments non enregistrés : {ex.Message}"); }
    }

    private async Task BouclerAsync(bool decouvrir, CancellationToken ct)
    {
        try
        {
            // Découverte : demandée (« Forcer la mise à jour »), interrompue (annulée ou application fermée : elle reprend),
            // ou plus vieille d'une semaine.
            if (decouvrir || _externes.SudocEnCours != null
                || _externes.DerniereDecouverteSudoc is not { } d || DateTime.Now - d > IntervalleDecouverte)
                await DecouvrirSudocAsync(ct);
            await CompleterAsync(ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            EtatSources = "Sources externes : interrompues (voir journal)";
            DossierDonnees.Journaliser($"Sources externes interrompues : {ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            EnregistrerComplements();
        }
    }

    private bool _sudocEnCours;
    /// <summary>Vrai pendant la découverte Sudoc (barre de chargement sous celle de la BnF).</summary>
    public bool SudocEnCours
    {
        get => _sudocEnCours;
        private set
        {
            if (!Set(ref _sudocEnCours, value)) return;
            OnPropertyChanged(nameof(ChargementEnCours));
            CommandManagerRequery();
        }
    }

    /// <summary>Annulation de la seule recherche Sudoc (bouton « Annuler ») ; les compléments continuent.</summary>
    private CancellationTokenSource? _ctsDecouverte;

    private double _progressionSudoc;
    public double ProgressionSudoc { get => _progressionSudoc; private set => Set(ref _progressionSudoc, value); }

    private string _messageSudoc = "";
    public string MessageSudoc { get => _messageSudoc; private set => Set(ref _messageSudoc, value); }

    /// <summary>Sans base BnF (premier lancement, en parallèle du chargement BnF) : fenêtre des 3 derniers mois.</summary>
    private static readonly TimeSpan FenetreSansBnf = TimeSpan.FromDays(92);

    private async Task DecouvrirSudocAsync(CancellationToken ct)
    {
        var chrono = Stopwatch.StartNew();
        // La découverte tourne en même temps que le chargement BnF : elle part de la base BnF déjà connue
        // (ou de rien au premier lancement) ; la fusion par EAN écarte ensuite les livres que la BnF a aussi.
        // Découverte interrompue récemment (application fermée avant la fin) : on la reprend au lieu de tout recommencer,
        // avec sa fenêtre de dates (la base BnF a pu changer entre-temps, par exemple pendant un premier chargement).
        var reprise = _externes.SudocEnCours is { } r && DateTime.Now - r.Debut < IntervalleDecouverte ? r : null;
        var depuis = reprise?.Depuis
            ?? (_bnf.Count > 0 ? _bnf.Min(l => l.DateNotice) ?? DateTime.Today.AddYears(-1) : DateTime.Today - FenetreSansBnf);
        var eans = _bnf.Select(ServiceEnrichissement.Ean).Where(e => e.Length > 0).ToHashSet();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Iphigenie-Prototype/0.1");
        SudocEnCours = true;
        ProgressionSudoc = 0;
        MessageSudoc = "Sudoc · connexion…";
        var progression = new Progress<ProgressionDecouverte>(p =>
        {
            if (!SudocEnCours) return;
            ProgressionSudoc = 100 * p.Fraction;
            MessageSudoc = p.Message;
        });
        // Après chaque tranche (fil de l'interface) : avancement enregistré, livres déjà trouvés affichés.
        int dejaAffiches = reprise?.Trouves.Count ?? 0;
        bool finie = false;
        if (reprise != null) DossierDonnees.Journaliser($"Découverte Sudoc reprise ({reprise.Annee}, tranche {reprise.Tranche + 1}/{DecouverteSudoc.Tranches.Length}, {reprise.Trouves.Count} livres déjà trouvés).");
        var avancement = new Progress<EtatDecouverte>(etat =>
        {
            if (finie) return; // avancement arrivé après la fin : déjà remplacé par le résultat complet
            _externes.SudocEnCours = etat;
            try { _storeExternes.Enregistrer(_externes); }
            catch (Exception ex) { DossierDonnees.Journaliser($"Avancement Sudoc non enregistré : {ex.Message}"); }
            if (etat.Trouves.Count != dejaAffiches)
            {
                dejaAffiches = etat.Trouves.Count;
                _ = RafraichirListeAsync();
            }
        });
        using var annulation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ctsDecouverte = annulation;
        try
        {
            var trouves = await new DecouverteSudoc(http).DecouvrirAsync(depuis, eans, DateTime.Today, progression, annulation.Token,
                reprise, etat => ((IProgress<EtatDecouverte>)avancement).Report(etat));
            finie = true;
            _externes.Sudoc = trouves;
            _externes.SudocEnCours = null;
            _externes.DerniereDecouverteSudoc = DateTime.Now;
            _storeExternes.Enregistrer(_externes);
            DossierDonnees.Journaliser($"Découverte Sudoc : {trouves.Count} livres absents de la BnF en {chrono.Elapsed.TotalMinutes:0.0} min.");
            await RafraichirListeAsync();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Bouton « Annuler » : avancement gardé (reprise au prochain lancement), les compléments continuent.
            DossierDonnees.Journaliser("Recherche Sudoc annulée : elle reprendra au prochain lancement.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sudoc injoignable : on garde les livres de la découverte précédente.
            DossierDonnees.Journaliser($"Découverte Sudoc impossible : {ex.Message}");
        }
        finally
        {
            _ctsDecouverte = null;
            SudocEnCours = false;
            MessageSudoc = "";
        }
    }

    /// <summary>
    /// Pour « À propos » (pour le fun) : livres en français trouvés dans le Sudoc et absents de la BnF,
    /// comparés aux livres en français de la BnF sur la même période. Null sans découverte Sudoc.
    /// </summary>
    public string? ComparatifSudoc()
    {
        var sudocTrouves = _externes.Sudoc.Concat(_externes.SudocEnCours?.Trouves ?? Enumerable.Empty<Book>()).ToList();
        if (_bnf.Count == 0 || sudocTrouves.Count == 0) return null;
        var absents = FusionSources.Fusionner(_bnf, sudocTrouves).Count(l => l.OrigineEffective == Sources.Sudoc);
        if (absents == 0) return null;
        var depuis = _bnf.Min(l => l.DateNotice) ?? DateTime.Today;
        var bnf = _bnf.Count(l => l.EstEnFrancais);
        var auMoins = _externes.SudocEnCours != null || sudocTrouves.Count >= DecouverteSudoc.PlafondParDefaut ? "au moins " : "";
        var pourcent = 100.0 * absents / Math.Max(1, bnf);
        var enCours = _externes.SudocEnCours != null ? " (recherche Sudoc encore en cours)" : "";
        return $"Le saviez-vous ? Depuis le {depuis:dd/MM/yyyy}, le Sudoc connaît {auMoins}{absents.ToString("N0", Fr)} livres en français " +
               $"absents de la BnF, contre {bnf.ToString("N0", Fr)} livres en français à la BnF : " +
               $"{auMoins}{pourcent.ToString("0", Fr)} % de livres en plus{enCours} !";
    }

    private async Task CompleterAsync(CancellationToken ct)
    {
        int faits = 0;
        while (!ct.IsCancellationRequested)
        {
            var livre = Suivant();
            if (livre == null)
            {
                MettreAJourEtatComplements(enAttente: true);
                await _reveil.WaitAsync(TimeSpan.FromMinutes(5), ct); // tout est à jour : on attend une sélection ou un délai
                continue;
            }
            var complement = await _service.EnrichirAsync(livre, ct);
            livre.Complement = complement; // la grille et la fiche se mettent à jour
            if (++faits % 25 == 0) EnregistrerComplements();
            if (faits % 5 == 0) MettreAJourEtatComplements(enAttente: false);
        }
    }

    /// <summary>Prochain livre à compléter : la sélection, puis la liste affichée (dans l'ordre), puis le reste.</summary>
    private Book? Suivant()
    {
        if (_prioritaire is { } p)
        {
            _prioritaire = null;
            if (_service.AConsulter(p)) return p;
        }
        if (Selection is { } s && _service.AConsulter(s)) return s;
        return Livres.FirstOrDefault(_service.AConsulter) ?? _tous.FirstOrDefault(_service.AConsulter);
    }

    private void MettreAJourEtatComplements(bool enAttente)
    {
        int avecEan = 0, verifies = 0;
        foreach (var l in _tous)
        {
            if (ServiceEnrichissement.Ean(l).Length == 0) continue;
            avecEan++;
            if (l.Complement != null && !_service.AConsulter(l)) verifies++;
        }
        var pause = GoogleBooksClient.LimiteurPartage.PauseJusqua is { } fin && fin > DateTime.Now
            ? $" · Google Books en pause jusqu'à {(fin.Date == DateTime.Today ? "" : fin.Date == DateTime.Today.AddDays(1) ? "demain " : $"{fin:dd/MM} ")}{fin:HH:mm}" + (_google.AvecCle ? "" : " (sans clé)")
            : "";
        EtatSources = enAttente
            ? $"Compléments Sudoc / Google Books à jour ({verifies:N0} livres){pause}"
            : $"Compléments Sudoc / Google Books : {verifies:N0} / {avecEan:N0} livres{pause}";
    }
}

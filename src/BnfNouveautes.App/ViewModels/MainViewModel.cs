// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using BnfNouveautes.Core.Bnf;
using BnfNouveautes.Core.Commandes;
using BnfNouveautes.Core.Enrichissement;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Search;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.App.ViewModels;

/// <param name="Code">Code BnF, ou nom du genre simplifié si <paramref name="Famille"/> ; null pour « Tous les genres ».</param>
public sealed record OptionGenre(string? Code, string Libelle, int Nombre, bool Famille = false)
{
    public string Affichage => Code == null ? Libelle : Famille ? $"{Libelle} ({Nombre})" : $"{Code} – {Libelle} ({Nombre})";
}

public sealed record OptionPublic(PublicCible Valeur, string Libelle, int Nombre)
{
    public string Affichage => $"{Libelle} ({Nombre})";
}

public sealed partial class MainViewModel : ObservableObject
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private readonly CatalogueStore _store = new();
    private readonly DispatcherTimer _debounce;
    private List<Book> _tous = new();
    private RechercheLivres _recherche = new(Array.Empty<Book>());
    private CancellationTokenSource? _cts;

    public MainViewModel()
    {
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); AppliquerFiltres(); };

        MettreAJourCommand = new RelayCommand(_ => ForcerMiseAJourAsync(), _ => !EnCours);
        AnnulerCommand = new RelayCommand(() => _cts?.Cancel(), () => EnCours);
        EffacerFiltresCommand = new RelayCommand(EffacerFiltres);
        OuvrirNoticeCommand = new RelayCommand(OuvrirNotice, () => Selection != null);
        RetirerDuPanierCommand = new RelayCommand(p => { if (p is LignePanier l) Paniers.Contenant(l)?.Retirer(l); return Task.CompletedTask; });
        PlusUnCommand = new RelayCommand(p => { if (p is LignePanier l) l.Quantite++; return Task.CompletedTask; });
        MoinsUnCommand = new RelayCommand(p => { if (p is LignePanier l) l.Quantite--; return Task.CompletedTask; },
                                          p => p is LignePanier { Quantite: > 1 });

        try
        {
            if (_paniersStore.Charger() is { } enregistres) Paniers.Charger(enregistres);
        }
        catch
        {
            // Paniers illisibles : on repart d'un panier vide (le fichier sera réécrit au prochain ajout).
        }
        Paniers.Modifie += (_, _) => EnregistrerPaniers();

        var preferences = _preferencesStore.Charger();
        _classification12 = preferences.Classification12Genres;
        _sourcesExternes = preferences.SourcesExternes;
        AdresseMoccam = preferences.AdresseMoccam;
        _externes = _storeExternes.Charger();
        // Clé Google Books du Gestionnaire d'identifiants Windows (sinon variable d'environnement, sinon sans clé).
        ChangerCleGoogle(CoffreIdentifiants.EssayerLire(CoffreIdentifiants.CibleGoogle)?.Secret);
        RafraichirPublics();
    }

    // ---------- Préférences ----------

    private readonly PreferencesStore _preferencesStore = new();

    private bool _classification12;
    /// <summary>Genres affichés et filtrés selon la classification simplifiée en 12 genres (au lieu du classement BnF).</summary>
    public bool Classification12Genres
    {
        get => _classification12;
        set
        {
            if (!Set(ref _classification12, value)) return;
            OnPropertyChanged(nameof(ClassificationBnf));
            EnregistrerPreferences();
            _genre = null; // le filtre de genre revient à « Tous les genres »
            RafraichirGenres();
            Relancer();
        }
    }

    public bool ClassificationBnf => !Classification12Genres;

    private bool _sourcesExternes = true;
    /// <summary>Sudoc et Google Books : ajout des livres absents de la BnF et compléments des notices.</summary>
    public bool SourcesExternes
    {
        get => _sourcesExternes;
        set
        {
            if (!Set(ref _sourcesExternes, value)) return;
            EnregistrerPreferences();
            if (value) DemarrerSourcesExternes(decouvrir: false);
            else ArreterSourcesExternes();
            _ = RafraichirListeAsync();
        }
    }

    private void EnregistrerPreferences()
    {
        try { _preferencesStore.Enregistrer(new Preferences { Classification12Genres = _classification12, SourcesExternes = _sourcesExternes, AdresseMoccam = AdresseMoccam }); }
        catch { /* préférence non enregistrée : sans conséquence */ }
    }

    // ---------- Paniers ----------

    private readonly PaniersStore _paniersStore = new();

    /// <summary>Les paniers, dans l'ordre des onglets (au moins un).</summary>
    public Paniers Paniers { get; } = new();

    public RelayCommand RetirerDuPanierCommand { get; }
    public RelayCommand PlusUnCommand { get; }
    public RelayCommand MoinsUnCommand { get; }

    /// <summary>Ajoute le livre au panier donné, ou au premier panier (une quantité de plus s'il y est déjà).</summary>
    public (LignePanier Ligne, bool Nouvelle) AjouterAuPanier(Book livre, Panier? panier = null) =>
        (panier ?? Paniers.Premier).Ajouter(livre);

    private void EnregistrerPaniers()
    {
        try { _paniersStore.Enregistrer(Paniers.VersEnregistrement()); }
        catch { /* disque plein ou fichier verrouillé : les paniers restent en mémoire */ }
    }

    // ---------- Données affichées ----------

    public CollectionEnVrac<Book> Livres { get; } = new();
    public ObservableCollection<OptionGenre> Genres { get; } = new();
    public ObservableCollection<OptionPublic> Publics { get; } = new();
    public CollectionEnVrac<string> Editeurs { get; } = new();

    private Book? _selection;
    public Book? Selection { get => _selection; set { if (Set(ref _selection, value)) SelectionChangee(value); } }

    partial void SelectionChangee(Book? livre);

    // ---------- Recherche et filtres ----------

    private string _texteLibre = "";
    public string TexteLibre { get => _texteLibre; set { if (Set(ref _texteLibre, value)) Relancer(); } }

    private string _titre = "";
    public string FiltreTitre { get => _titre; set { if (Set(ref _titre, value)) Relancer(); } }

    private string _auteur = "";
    public string FiltreAuteur { get => _auteur; set { if (Set(ref _auteur, value)) Relancer(); } }

    private string _editeur = "";
    public string FiltreEditeur { get => _editeur; set { if (Set(ref _editeur, value)) Relancer(); } }

    private OptionGenre? _genre;
    public OptionGenre? FiltreGenre { get => _genre; set { if (Set(ref _genre, value)) Relancer(); } }

    private bool _afficherGuides;
    /// <summary>Les guides touristiques sont masqués par défaut.</summary>
    public bool AfficherGuides { get => _afficherGuides; set { if (Set(ref _afficherGuides, value)) { RafraichirPublics(); RafraichirGenres(); Relancer(); } } }

    private bool _afficherEtrangers;
    /// <summary>Les livres en langue étrangère sont masqués par défaut.</summary>
    public bool AfficherLanguesEtrangeres { get => _afficherEtrangers; set { if (Set(ref _afficherEtrangers, value)) { RafraichirPublics(); RafraichirGenres(); Relancer(); } } }

    private OptionPublic? _public;
    /// <summary>Tous publics, jeunesse uniquement ou adulte uniquement.</summary>
    public OptionPublic? FiltrePublic { get => _public; set { if (Set(ref _public, value)) { RafraichirGenres(); Relancer(); } } }

    private PublicCible PublicChoisi => FiltrePublic?.Valeur ?? PublicCible.Tous;

    // ---------- État ----------

    private bool _enCours;
    public bool EnCours { get => _enCours; private set { if (Set(ref _enCours, value)) CommandManagerRequery(); } }

    private string _messageProgression = "";
    public string MessageProgression { get => _messageProgression; private set => Set(ref _messageProgression, value); }

    private double _progression;
    public double Progression { get => _progression; private set => Set(ref _progression, value); }

    private string _statut = "Chargement…";
    public string Statut { get => _statut; private set => Set(ref _statut, value); }

    private DateTime? _derniereMiseAJour;

    public RelayCommand MettreAJourCommand { get; }
    public RelayCommand AnnulerCommand { get; }
    public RelayCommand EffacerFiltresCommand { get; }
    public RelayCommand OuvrirNoticeCommand { get; }

    public string CheminFichier => _store.Chemin;

    // ---------- Cycle de vie ----------

    /// <summary>
    /// Au lancement : affiche tout de suite la base locale (si elle existe), puis la met à jour
    /// depuis la BnF en arrière-plan. Pas de tâche planifiée ni de service.
    /// </summary>
    public async Task InitialiserAsync()
    {
        bool baseLocale = false;
        var chrono = Stopwatch.StartNew();
        try
        {
            var local = await _store.ChargerAsync();
            if (local != null && local.Livres.Count > 0)
            {
                _local = local;
                _derniereMiseAJour = local.DerniereMiseAJour;
                await ChargerAsync(local.Livres);
                baseLocale = true;
                DossierDonnees.Journaliser($"Lancement : {local.Livres.Count} livres locaux affichés en {chrono.ElapsedMilliseconds} ms.");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Le fichier local est illisible, il va être reconstruit.\n\n{ex.Message}",
                "Base locale", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // Sudoc en même temps que la BnF (découverte si elle date de plus d'une semaine, puis compléments).
        DemarrerSourcesExternes(decouvrir: false);

        // Au lancement : mise à jour incrémentale (rechargement complet seulement si nécessaire).
        // Si une base locale est affichée, un échec réseau ne doit pas bloquer : simple message discret.
        await MettreAJourAsync(silencieux: baseLocale, complete: false);
    }

    /// <summary>Bouton « Forcer la mise à jour » : rechargement complet BnF, puis nouvelle découverte Sudoc.</summary>
    private Task ForcerMiseAJourAsync()
    {
        if (EnCours) return Task.CompletedTask;
        DemarrerSourcesExternes(decouvrir: true); // nouvelle découverte Sudoc, en même temps que la BnF
        return MettreAJourAsync(silencieux: false, complete: true);
    }

    /// <summary>Catalogue local actuel (base de la mise à jour incrémentale).</summary>
    private CatalogueLocal? _local;

    /// <param name="complete">Vrai : rechargement complet (bouton « Forcer la mise à jour ») ; faux : incrémental si possible.</param>
    private async Task MettreAJourAsync(bool silencieux = false, bool complete = true)
    {
        if (EnCours) return;
        EnCours = true;
        Progression = 0;
        MessageProgression = ConnexionBnf;
        _cts = new CancellationTokenSource();
        try
        {
            var debut = DateTime.Now;
            using var client = new BnfSruClient();
            var updater = new CatalogueUpdater(client) { Objectif = CatalogueUpdater.ObjectifParDefaut };
            bool finie = false;
            var progress = new Progress<ProgressionMiseAJour>(p =>
            {
                if (finie) return;
                Progression = Math.Min(100, 100.0 * p.LivresRecuperes / Math.Max(1, p.Objectif));
                MessageProgression = p.Message;
            });
            // Comme pour le Sudoc : après chaque fenêtre de dates, avancement enregistré (reprise après fermeture)
            // et livres déjà reçus affichés, complétés par les plus anciens de la base précédente.
            var precedents = _local?.Livres ?? new List<Book>();
            var avancement = new Progress<(EtatRechargement Etat, List<Book> Recus)>(a =>
            {
                if (finie) return;
                var affiches = CatalogueUpdater.Fusionner(
                    precedents.Where(l => l.DateNotice is not { } d || d < a.Etat.ProchaineFin), a.Recus,
                    updater.Objectif, updater.CompteDansObjectif);
                var partiel = new CatalogueLocal
                {
                    DerniereMiseAJour = _local?.DerniereMiseAJour, Objectif = updater.Objectif,
                    Livres = affiches, RechargementEnCours = a.Etat,
                };
                _local = partiel;
                _ = EnregistrerPartielAsync(partiel, () => finie);
                _ = ChargerAsync(affiches);
            });
            void ApresFenetre(EtatRechargement etat, List<Book> recus) =>
                ((IProgress<(EtatRechargement, List<Book>)>)avancement).Report((etat, recus));

            var chrono = Stopwatch.StartNew();
            var resultat = complete
                ? new ResultatMiseAJour(await updater.RecupererDerniersLivresAsync(progress, _cts.Token, apresFenetre: ApresFenetre), true, 0, chrono.Elapsed)
                : await updater.MettreAJourAsync(_local, progress, _cts.Token, ApresFenetre);
            finie = true;

            var catalogue = new CatalogueLocal { DerniereMiseAJour = debut, Objectif = updater.Objectif, Livres = resultat.Livres };
            await _verrouCatalogue.WaitAsync();
            try { await _store.EnregistrerAsync(catalogue); }
            finally { _verrouCatalogue.Release(); }
            _local = catalogue;
            _derniereMiseAJour = debut;
            // Rien de nouveau : inutile de recharger la grille.
            if (resultat.Complete || resultat.NoticesRecues > 0) await ChargerAsync(resultat.Livres);
            MessageProgression = "";
            DossierDonnees.Journaliser(resultat.Complete
                ? $"Rechargement complet{(resultat.Raison != null ? $" ({resultat.Raison})" : "")} : {resultat.Livres.Count} livres en {resultat.Duree.TotalSeconds:0} s."
                : $"Mise à jour incrémentale : {resultat.NoticesRecues} notices reçues en {resultat.Duree.TotalSeconds:0.0} s.");
        }
        catch (OperationCanceledException)
        {
            MessageProgression = _local?.RechargementEnCours != null
                ? "Mise à jour BnF interrompue : les livres déjà reçus sont gardés, elle reprendra au prochain lancement."
                : "Mise à jour annulée : la base précédente est conservée.";
        }
        catch (Exception ex) when (silencieux)
        {
            MessageProgression = $"Mise à jour impossible ({ex.Message}). Affichage de la base locale.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"La mise à jour depuis la BnF a échoué. La base précédente est conservée.\n\n{ex.Message}",
                "Mise à jour", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            EnCours = false;
            _cts?.Dispose();
            _cts = null;
            if (MessageProgression == ConnexionBnf) MessageProgression = "";
            MettreAJourStatut();
        }

        // Sources externes déjà lancées en même temps que la BnF : on les réveille avec la nouvelle liste
        // (ou on les lance si elles ne l'étaient pas, par exemple après une annulation).
        if (_bnf.Count > 0) DemarrerSourcesExternes(decouvrir: false);
    }

    private const string ConnexionBnf = "BnF · connexion…";

    /// <summary>Un seul enregistrement du catalogue à la fois (avancement d'un rechargement et résultat final).</summary>
    private readonly SemaphoreSlim _verrouCatalogue = new(1, 1);

    /// <summary>Enregistre l'avancement d'un rechargement, sauf s'il est déjà terminé (le résultat final ne doit pas être écrasé).</summary>
    private async Task EnregistrerPartielAsync(CatalogueLocal partiel, Func<bool> termine)
    {
        await _verrouCatalogue.WaitAsync();
        try { if (!termine()) await _store.EnregistrerAsync(partiel); }
        catch (Exception ex) { DossierDonnees.Journaliser($"Avancement BnF non enregistré : {ex.Message}"); }
        finally { _verrouCatalogue.Release(); }
    }

    /// <summary>Livres BnF (sans les ajouts des autres sources).</summary>
    private List<Book> _bnf = new();

    private Task RafraichirListeAsync() => ChargerAsync(_bnf);

    /// <summary>
    /// Affiche une nouvelle liste BnF, fusionnée par EAN avec les livres des autres sources si elles sont activées.
    /// L'index de recherche et la liste des éditeurs sont construits en arrière-plan, une fois par chargement.
    /// </summary>
    /// <summary>Numéro du dernier chargement demandé : un chargement dépassé (BnF et Sudoc en parallèle) n'est pas appliqué.</summary>
    private int _versionChargement;

    private async Task ChargerAsync(List<Book> bnf)
    {
        var version = ++_versionChargement;
        _bnf = bnf;
        // Les livres importés (Moccam) restent affichés même si Sudoc / Google Books sont désactivés.
        var avecSources = SourcesExternes;
        var externes = (avecSources ? _externes.Tous : _externes.Importes).ToList();
        var service = _service; // chargé ici (fil de l'interface), pas dans la tâche de fond
        var (livres, recherche, editeurs) = await Task.Run(() =>
        {
            var fusion = FusionSources.Fusionner(bnf, externes);
            foreach (var l in fusion)
            {
                var c = ServiceEnrichissement.Ean(l) is { Length: > 0 } ean ? service.Obtenir(ean) : null;
                l.Complement = avecSources || c?.Moccam == null ? (avecSources ? c : null) : new Complement { Ean = c.Ean, Moccam = c.Moccam };
            }
            return (fusion, new RechercheLivres(fusion),
                fusion.SelectMany(l => l.Editeurs).Distinct(StringComparer.OrdinalIgnoreCase)
                      .OrderBy(e => e, StringComparer.Create(Fr, true)).ToList());
        });
        if (version != _versionChargement) return; // un chargement plus récent a été demandé entre-temps

        _tous = livres;
        RafraichirSources();
        _recherche = recherche;

        RafraichirPublics();
        RafraichirGenres();
        Editeurs.Remplacer(editeurs);

        AppliquerFiltres();
    }

    private bool EstAffichable(Book l) =>
        (AfficherGuides || !l.EstGuideTouristique) && (AfficherLanguesEtrangeres || l.EstEnFrancais);

    /// <summary>Liste des genres avec le nombre de livres affichables (selon les cases à cocher et le public choisi).</summary>
    private void RafraichirGenres()
    {
        var codeActuel = FiltreGenre?.Code;
        var affichables = _tous.Where(l => EstAffichable(l) && RechercheLivres.CorrespondAuPublic(l, PublicChoisi)).ToList();
        Genres.Clear();
        Genres.Add(new OptionGenre(null, "Tous les genres", affichables.Count));
        if (Classification12Genres)
        {
            var parFamille = affichables.GroupBy(l => l.FamilleGenre).ToDictionary(g => g.Key, g => g.Count());
            foreach (var f in FamillesGenre.Liste)
                Genres.Add(new OptionGenre(f, f, parFamille.GetValueOrDefault(f), Famille: true));
            if (parFamille.TryGetValue(FamillesGenre.NonClasse, out var nonClasses))
                Genres.Add(new OptionGenre(FamillesGenre.NonClasse, FamillesGenre.NonClasse, nonClasses, Famille: true));
        }
        else
        {
            foreach (var g in affichables.Where(l => l.CodeGenre.Length > 0)
                                         .GroupBy(l => l.CodeGenre)
                                         .OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                Genres.Add(new OptionGenre(g.Key, CadreClassement.Libelle(g.Key), g.Count()));
            }
        }
        _genre = Genres.FirstOrDefault(g => g.Code == codeActuel) ?? Genres[0];
        OnPropertyChanged(nameof(FiltreGenre));
    }

    /// <summary>Choix du public avec le nombre de livres affichables (selon les cases à cocher).</summary>
    private void RafraichirPublics()
    {
        var actuel = PublicChoisi;
        var affichables = _tous.Where(EstAffichable).ToList();
        var jeunesse = affichables.Count(l => l.EstJeunesse);
        Publics.Clear();
        Publics.Add(new OptionPublic(PublicCible.Tous, "Tous publics", affichables.Count));
        Publics.Add(new OptionPublic(PublicCible.Jeunesse, "Jeunesse uniquement", jeunesse));
        Publics.Add(new OptionPublic(PublicCible.Adulte, "Adulte uniquement", affichables.Count - jeunesse));
        _public = Publics.First(p => p.Valeur == actuel);
        OnPropertyChanged(nameof(FiltrePublic));
    }

    // ---------- Filtrage ----------

    private void Relancer()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private void AppliquerFiltres()
    {
        var criteres = new CriteresRecherche(TexteLibre, FiltreTitre, FiltreAuteur, FiltreEditeur, FiltreGenre?.Code,
            AfficherGuides, AfficherLanguesEtrangeres, Classification12Genres, PublicChoisi);
        var resultat = _recherche.Filtrer(criteres).Where(SourceAffichee).ToList();

        var selection = Selection;
        var chrono = Stopwatch.StartNew();
        Livres.Remplacer(resultat); // une seule notification pour toute la liste (jusqu'à ~12 000 livres)
        // Après une mise à jour, le livre sélectionné est un nouvel objet : on le retrouve par son ARK.
        Selection = selection == null ? null
            : resultat.FirstOrDefault(l => ReferenceEquals(l, selection))
              ?? (selection.Ark.Length > 0 ? resultat.FirstOrDefault(l => l.Ark == selection.Ark) : null);
        MettreAJourStatut();
        if (chrono.ElapsedMilliseconds > 300)
            DossierDonnees.Journaliser($"Filtrage lent : {resultat.Count} livres affichés en {chrono.ElapsedMilliseconds} ms.");
    }

    private void EffacerFiltres()
    {
        _texteLibre = _titre = _auteur = _editeur = "";
        _public = Publics.FirstOrDefault();
        _genre = null;
        RafraichirGenres(); // les nombres par genre dépendent du public
        foreach (var p in new[] { nameof(TexteLibre), nameof(FiltreTitre), nameof(FiltreAuteur), nameof(FiltreEditeur), nameof(FiltrePublic), nameof(FiltreGenre) })
            OnPropertyChanged(p);
        AppliquerFiltres();
    }

    private void MettreAJourStatut()
    {
        var maj = _derniereMiseAJour is { } d ? $"base mise à jour le {d.ToString("dd/MM/yyyy 'à' HH:mm", Fr)}" : "base jamais mise à jour";
        var plage = _bnf.Count > 0
            ? $" · notices BnF du {_bnf.Min(l => l.DateNotice):dd/MM/yyyy} au {_bnf.Max(l => l.DateNotice):dd/MM/yyyy}"
            : "";
        var masques = _tous.Count(l => !EstAffichable(l));
        var ajoutes = _tous.Count - _bnf.Count;
        var detailAjouts = ajoutes > 0 ? $", dont {ajoutes.ToString("N0", Fr)} hors BnF" : "";
        Statut = $"{Livres.Count.ToString("N0", Fr)} livre(s) affiché(s) sur {(_tous.Count - masques).ToString("N0", Fr)}{detailAjouts} · {maj}{plage}";
    }

    private void OuvrirNotice()
    {
        if (Selection?.UrlNotice is { Length: > 0 } url)
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private static void CommandManagerRequery() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();
}

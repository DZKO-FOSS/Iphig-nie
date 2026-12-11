// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using BnfNouveautes.App.ViewModels;
using BnfNouveautes.Core.Commandes;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        Loaded += async (_, _) => await _vm.InitialiserAsync();
        Closed += (_, _) => _vm.Fermer(); // arrête la tâche de fond Sudoc / Google Books et enregistre les compléments

        InitialiserOngletsPaniers();

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Classification12Genres)) MettreAJourColonneGenre();
        };
        MettreAJourColonneGenre();
    }

    /// <summary>La colonne Genre montre la rubrique BnF ou l'un des 12 genres, selon la case à cocher.</summary>
    private void MettreAJourColonneGenre()
    {
        bool douze = _vm.Classification12Genres;
        if (Grille.Items.SortDescriptions.Any(s => s.PropertyName is "CodeGenre" or "OrdreFamilleGenre"))
        {
            // Un tri sur la colonne Genre qui disparaît n'a plus de sens.
            Grille.Items.SortDescriptions.Clear();
            foreach (var c in Grille.Columns) c.SortDirection = null;
        }
        ColonneGenreBnf.Visibility = douze ? Visibility.Collapsed : Visibility.Visible;
        ColonneGenre12.Visibility = douze ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Ajout au panier ----------

    /// <summary>Double-clic sur un livre de la grille : ajout au premier panier (la notice BnF reste accessible depuis la fiche).</summary>
    private void Grille_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        var ligne = TrouverParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (ligne?.Item is not Book livre) return; // en-tête, barre de défilement, zone vide…
        e.Handled = true;
        AjouterAvecAnimation(livre, ligne, new Point(26, ligne.ActualHeight / 2));
    }

    /// <summary>Clic droit sur un livre : menu « Ajouter à… » avec la liste des paniers.</summary>
    private void Grille_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var ligne = TrouverParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (ligne?.Item is not Book livre) return;
        e.Handled = true;
        _vm.Selection = livre;

        var origine = new Point(26, ligne.ActualHeight / 2);
        var menu = new ContextMenu { PlacementTarget = ligne, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        menu.Items.Add(new MenuItem
        {
            Header = "Ajouter à…", IsEnabled = false, FontWeight = FontWeights.SemiBold,
        });
        foreach (var panier in _vm.Paniers.Liste)
        {
            var p = panier;
            var item = new MenuItem
            {
                Header = $"{Raccourcir(p.Nom, 40)}  ({p.NombreExemplaires})",
                ToolTip = p.Nom.Length > 40 ? p.Nom : null,
                Icon = new System.Windows.Shapes.Ellipse
                {
                    Width = 11, Height = 11,
                    Fill = new SolidColorBrush(Converters.CouleurVersPinceauConverter.Couleur(p.Couleur)),
                },
            };
            item.Click += (_, _) => AjouterAvecAnimation(livre, ligne, origine, p);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var nouveau = new MenuItem { Header = "Nouveau panier…", IsEnabled = _vm.Paniers.PeutCreer };
        if (!_vm.Paniers.PeutCreer)
        {
            nouveau.ToolTip = $"{Paniers.Maximum} paniers maximum";
            ToolTipService.SetShowOnDisabled(nouveau, true);
        }
        nouveau.Click += (_, _) =>
        {
            if (_vm.Paniers.Creer() is not { } p) return;
            UpdateLayout(); // l'onglet du nouveau panier doit exister pour y faire voler le livre
            AjouterAvecAnimation(livre, ligne, origine, p);
            CommencerRenommage(p);
        };
        menu.Items.Add(nouveau);
        menu.IsOpen = true;
    }

    private void AjouterSelection_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selection is not { } livre) return;
        if (CouvertureDetail.Source != null && CouvertureDetail.ActualWidth > 0)
            AjouterAvecAnimation(livre, CouvertureDetail, new Point(CouvertureDetail.ActualWidth / 2, CouvertureDetail.ActualHeight / 2));
        else if (sender is FrameworkElement bouton)
            AjouterAvecAnimation(livre, bouton, new Point(bouton.ActualWidth / 2, bouton.ActualHeight / 2));
    }

    /// <summary>Ajoute le livre au panier donné (par défaut le premier) et fait voler la couverture jusqu'à son onglet.</summary>
    private void AjouterAvecAnimation(Book livre, FrameworkElement origine, Point pointOrigine, Panier? panier = null)
    {
        panier ??= _vm.Paniers.Premier;
        _vm.AjouterAuPanier(livre, panier);

        // L'animation n'est qu'un agrément : un échec ne doit jamais afficher d'erreur ni empêcher l'ajout.
        try
        {
            AnimerAjout(livre, origine, pointOrigine, panier);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Animation d'ajout au panier : {ex}");
            BnfNouveautes.Core.Storage.DossierDonnees.Journaliser($"Animation d'ajout au panier : {ex}");
        }
    }

    private void AnimerAjout(Book livre, FrameworkElement origine, Point pointOrigine, Panier panier)
    {
        var couleur = Converters.CouleurVersPinceauConverter.Couleur(panier.Couleur);
        var entete = EnteteDe(panier);
        var icone = entete == null ? null : TrouverDescendant<TextBlock>(entete, "IconePanier");
        var badge = entete == null ? null : TrouverDescendant<Border>(entete, "BadgePanier");

        if (!SystemParameters.ClientAreaAnimation || icone == null || !origine.IsVisible)
        {
            // Animations réduites dans Windows (ou onglet introuvable) : seul le compteur s'anime, sobrement.
            RebondirBadge(badge, icone, couleur);
            return;
        }

        var depart = origine.TranslatePoint(pointOrigine, Calque);
        var arrivee = icone.TranslatePoint(new Point(icone.ActualWidth / 2, icone.ActualHeight / 2), Calque);
        AfficherPlusUn(depart, couleur);
        FaireVolerCouverture(livre, depart, arrivee, () =>
        {
            try
            {
                RebondirBadge(badge, icone, couleur);
                LancerConfettis(arrivee, couleur);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Animation d'arrivée dans le panier : {ex}");
                BnfNouveautes.Core.Storage.DossierDonnees.Journaliser($"Animation d'arrivée dans le panier : {ex}");
            }
        });
    }

    // ---------- Panier : export, vidage ----------

    private async void ExporterPanier_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Panier panier || panier.Lignes.Count == 0) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"Exporter « {panier.Nom} »",
            Filter = "Fichier CSV pour Excel (*.csv)|*.csv",
            FileName = $"{NomDeFichier(panier.Nom)}-{DateTime.Now:yyyy-MM-dd}.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            await PanierExport.EnregistrerCsvAsync(panier, dlg.FileName, _vm.Classification12Genres);
        }
        catch (IOException ex)
        {
            MessageBox.Show(this, $"Impossible d'écrire le fichier (est-il ouvert dans Excel ?).\n\n{ex.Message}",
                "Exporter le panier", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        catch (UnauthorizedAccessException ex)
        {
            MessageBox.Show(this, $"Accès refusé à cet emplacement.\n\n{ex.Message}",
                "Exporter le panier", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var ouvrir = MessageBox.Show(this, $"Panier exporté :\n{dlg.FileName}\n\nOuvrir le fichier maintenant ?",
            "Exporter le panier", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (ouvrir == MessageBoxResult.Yes)
        {
            try { Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true }); }
            catch { /* aucune application associée aux fichiers .csv */ }
        }
    }

    /// <summary>Coupe un texte trop long avec « … » (les emojis ne sont pas coupés en deux).</summary>
    internal static string Raccourcir(string texte, int max)
    {
        var info = new System.Globalization.StringInfo(texte);
        return info.LengthInTextElements <= max ? texte : info.SubstringByTextElements(0, max - 1).TrimEnd() + "…";
    }

    /// <summary>Nom de panier utilisable comme nom de fichier.</summary>
    internal static string NomDeFichier(string nom)
    {
        var invalides = Path.GetInvalidFileNameChars();
        var s = new string(nom.Select(c => invalides.Contains(c) ? '-' : c).ToArray()).Trim().Trim('.');
        return s.Length == 0 ? "panier" : s;
    }

    private void ViderPanier_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Panier panier || panier.Lignes.Count == 0) return;
        var ok = MessageBox.Show(this, $"Retirer les {panier.Lignes.Count} titre(s) du panier « {panier.Nom} » ?",
            "Vider le panier", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (ok == MessageBoxResult.Yes) panier.Vider();
    }

    // ---------- Divers ----------

    /// <summary>Taper une recherche ramène sur l'onglet des nouveautés.</summary>
    private void Recherche_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Recherche.IsKeyboardFocused && Onglets.SelectedIndex != 0) Onglets.SelectedIndex = 0;
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        if (e.Uri != null) Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    /// <summary>Remonte l'arbre (visuel, ou logique pour les Run et autres éléments de texte) jusqu'au parent de type T.</summary>
    private static T? TrouverParent<T>(DependencyObject? o) where T : DependencyObject
    {
        while (o != null && o is not T)
            o = o is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o);
        return o as T;
    }

    /// <summary>Premier descendant visuel de type T portant ce nom.</summary>
    private static T? TrouverDescendant<T>(DependencyObject? racine, string nom) where T : FrameworkElement
    {
        if (racine == null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(racine); i++)
        {
            var enfant = VisualTreeHelper.GetChild(racine, i);
            if (enfant is T t && t.Name == nom) return t;
            if (TrouverDescendant<T>(enfant, nom) is { } trouve) return trouve;
        }
        return null;
    }
}

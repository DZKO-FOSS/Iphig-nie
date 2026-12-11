// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BnfNouveautes.Core.Commandes;

namespace BnfNouveautes.App;

/// <summary>
/// Onglets des paniers : « Nouveautés » toujours en premier, puis un onglet par panier dans l'ordre de
/// <see cref="Paniers.Liste"/>, puis « + » en dernier. Renommage dans l'onglet (double-clic), menu contextuel
/// (renommer, couleur, déplacer, supprimer) et glisser-déposer des onglets pour les réorganiser.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<Panier, TabItem> _onglets = new();
    private bool _synchronisation;
    private Point _debutGlisser;
    private Panier? _panierGlisse;

    private void InitialiserOngletsPaniers()
    {
        _vm.Paniers.Liste.CollectionChanged += (_, _) => SynchroniserOnglets();
        Onglets.SelectionChanged += Onglets_SelectionChanged;
        SynchroniserOnglets();
    }

    /// <summary>Met les onglets des paniers dans l'ordre de la liste, entre « Nouveautés » et « + ».</summary>
    private void SynchroniserOnglets()
    {
        _synchronisation = true;
        try
        {
            var selection = Onglets.SelectedItem;
            int indexSelection = Onglets.SelectedIndex;

            foreach (var (panier, onglet) in _onglets.Where(kv => !_vm.Paniers.Liste.Contains(kv.Key)).ToList())
            {
                Onglets.Items.Remove(onglet);
                _onglets.Remove(panier);
            }

            for (int i = 0; i < _vm.Paniers.Liste.Count; i++)
            {
                var panier = _vm.Paniers.Liste[i];
                if (!_onglets.TryGetValue(panier, out var onglet))
                {
                    onglet = new TabItem
                    {
                        DataContext = panier,
                        Header = panier,
                        HeaderTemplate = (DataTemplate)FindResource("EntetePanier"),
                        Content = panier,
                        ContentTemplate = (DataTemplate)FindResource("ContenuPanier"),
                    };
                    _onglets[panier] = onglet;
                }
                int voulu = i + 1; // après « Nouveautés »
                int actuel = Onglets.Items.IndexOf(onglet);
                if (actuel != voulu)
                {
                    if (actuel >= 0) Onglets.Items.Remove(onglet);
                    Onglets.Items.Insert(voulu, onglet);
                }
            }

            if (selection != null && Onglets.Items.Contains(selection) && selection != OngletPlus)
                Onglets.SelectedItem = selection;
            else // onglet supprimé : on prend son voisin
                Onglets.SelectedIndex = Math.Clamp(indexSelection, 0, Onglets.Items.Count - 2);
        }
        finally
        {
            _synchronisation = false;
        }
        MettreAJourBoutonNouveauPanier();
    }

    private TabItem? OngletDe(Panier panier) => _onglets.GetValueOrDefault(panier);

    /// <summary>En-tête affiché (StackPanel « RacineEntete ») de l'onglet du panier.</summary>
    private FrameworkElement? EnteteDe(Panier panier)
    {
        var onglet = OngletDe(panier);
        if (onglet == null) return null;
        onglet.ApplyTemplate();
        onglet.UpdateLayout();
        return TrouverDescendant<StackPanel>(onglet, "RacineEntete");
    }

    /// <summary>L'onglet « + » ne se sélectionne pas (au clavier par exemple) : on revient à l'onglet précédent.</summary>
    private void Onglets_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Onglets || _synchronisation || Onglets.SelectedItem != OngletPlus) return;
        var precedent = e.RemovedItems.Count > 0 ? e.RemovedItems[0] : Onglets.Items[0];
        Dispatcher.BeginInvoke(() => Onglets.SelectedItem = precedent, DispatcherPriority.Input);
    }

    private void NouveauPanier_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Paniers.Creer() is { } panier && OngletDe(panier) is { } onglet) Onglets.SelectedItem = onglet;
    }

    /// <summary>« + » grisé quand le nombre maximal de paniers est atteint.</summary>
    private void MettreAJourBoutonNouveauPanier()
    {
        bool possible = _vm.Paniers.PeutCreer;
        BoutonNouveauPanier.IsEnabled = possible;
        BoutonNouveauPanier.ToolTip = possible ? "Créer un nouveau panier" : $"{Paniers.Maximum} paniers maximum";
    }

    // ---------- Renommage dans l'onglet ----------

    private static Panier? PanierDe(object? o) => (o as FrameworkElement)?.DataContext as Panier;

    private void CommencerRenommage(Panier panier)
    {
        if (EnteteDe(panier) is Panel entete) CommencerRenommage(entete);
    }

    private void CommencerRenommage(Panel entete)
    {
        if (PanierDe(entete) is not { } panier) return;
        var nom = TrouverDescendant<FrameworkElement>(entete, "NomPanier");
        var edition = TrouverDescendant<TextBox>(entete, "EditionNom");
        if (nom == null || edition == null) return;
        edition.Text = panier.Nom;
        nom.Visibility = Visibility.Collapsed;
        edition.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() =>
        {
            edition.Focus();
            Keyboard.Focus(edition);
            edition.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void TerminerRenommage(TextBox edition, bool valider)
    {
        if (edition.Visibility != Visibility.Visible) return;
        edition.Visibility = Visibility.Collapsed;
        if (edition.Parent is Panel entete && TrouverDescendant<FrameworkElement>(entete, "NomPanier") is { } nom)
            nom.Visibility = Visibility.Visible;
        if (valider && PanierDe(edition) is { } panier) _vm.Paniers.Renommer(panier, edition.Text);
    }

    /// <summary>Clic sur le nom en haut du contenu d'un panier : renommage sur place.</summary>
    private void NomContenu_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Parent is Panel zone)
        {
            CommencerRenommage(zone);
            e.Handled = true;
        }
    }

    private void EditionNom_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox edition) return;
        if (e.Key == Key.Enter) { TerminerRenommage(edition, true); e.Handled = true; }
        else if (e.Key == Key.Escape) { TerminerRenommage(edition, false); e.Handled = true; }
    }

    private void EditionNom_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox edition) TerminerRenommage(edition, true);
    }

    // ---------- Glisser-déposer des onglets ----------

    private void EntetePanier_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Panel entete || PanierDe(entete) is not { } panier) return;
        if (e.OriginalSource is DependencyObject o && TrouverParent<TextBox>(o) != null) return; // clic dans la zone de saisie du nom
        if (e.ClickCount == 2)
        {
            _panierGlisse = null;
            CommencerRenommage(entete);
            e.Handled = true;
            return;
        }
        _debutGlisser = e.GetPosition(this);
        _panierGlisse = panier;
    }

    private void EntetePanier_MouseMove(object sender, MouseEventArgs e)
    {
        if (_panierGlisse == null || sender is not FrameworkElement entete) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _panierGlisse = null; return; }
        var d = e.GetPosition(this) - _debutGlisser;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var panier = _panierGlisse;
        _panierGlisse = null;
        DragDrop.DoDragDrop(entete, new DataObject(typeof(Panier), panier), DragDropEffects.Move);
    }

    private void EntetePanier_DragOver(object sender, DragEventArgs e)
    {
        var source = e.Data.GetData(typeof(Panier)) as Panier;
        e.Effects = source != null && source != PanierDe(sender) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void EntetePanier_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(Panier)) is not Panier source || PanierDe(sender) is not { } cible || source == cible) return;
        e.Handled = true;
        _vm.Paniers.Deplacer(source, _vm.Paniers.Liste.IndexOf(cible));
        if (OngletDe(source) is { } onglet) Onglets.SelectedItem = onglet;
    }

    // ---------- Menu contextuel de l'onglet ----------

    private static Panier? PanierDuMenu(object sender) =>
        (sender as MenuItem)?.DataContext as Panier ?? ((sender as MenuItem)?.Parent as ContextMenu)?.DataContext as Panier;

    private void MenuOnglet_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || menu.DataContext is not Panier panier) return;
        int i = _vm.Paniers.Liste.IndexOf(panier);
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.IsEnabled = (item.Header as string) switch
            {
                "Déplacer à gauche" => i > 0,
                "Déplacer à droite" => i < _vm.Paniers.Liste.Count - 1,
                "Supprimer le panier…" => _vm.Paniers.PeutSupprimer,
                "Compléter via Moccam…" => Core.Enrichissement.MoccamClient.WebServicesDisponibles,
                _ => true,
            };
        }
    }

    private void RenommerPanier_Click(object sender, RoutedEventArgs e)
    {
        if (((sender as MenuItem)?.Parent as ContextMenu)?.PlacementTarget is Panel entete)
            CommencerRenommage(entete);
    }

    private void CouleurPanier_Click(object sender, RoutedEventArgs e)
    {
        if (PanierDuMenu(sender) is { } panier) _vm.Paniers.ChangerCouleur(panier);
    }

    private void PanierAGauche_Click(object sender, RoutedEventArgs e)
    {
        if (PanierDuMenu(sender) is { } panier) _vm.Paniers.DeplacerAGauche(panier);
    }

    private void PanierADroite_Click(object sender, RoutedEventArgs e)
    {
        if (PanierDuMenu(sender) is { } panier) _vm.Paniers.DeplacerADroite(panier);
    }

    private void SupprimerPanier_Click(object sender, RoutedEventArgs e)
    {
        if (PanierDuMenu(sender) is not { } panier || !_vm.Paniers.PeutSupprimer) return;
        var detail = panier.Lignes.Count > 0 ? $" et ses {panier.Lignes.Count} titre(s)" : "";
        var ok = MessageBox.Show(this, $"Supprimer le panier « {panier.Nom} »{detail} ?\n\nCette action est définitive.",
            "Supprimer le panier", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ok == MessageBoxResult.Yes) _vm.Paniers.Supprimer(panier);
    }
}

// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BnfNouveautes.Core.Commandes;
using BnfNouveautes.Core.Enrichissement;
using BnfNouveautes.Core.Models;
using Microsoft.Win32;

namespace BnfNouveautes.App;

/// <summary>Menu « Notices » (import UNIMARC / Moccam, export des EAN) et fenêtre « Connexions ».</summary>
public partial class MainWindow
{
    private bool _importEnCours;

    private void APropos_Click(object sender, RoutedEventArgs e) =>
        new AProposWindow(_vm.ComparatifSudoc()) { Owner = this }.ShowDialog();

    private void Connexions_Click(object sender, RoutedEventArgs e) =>
        new ConnexionsWindow(_vm) { Owner = this }.ShowDialog();

    private void BoutonNotices_Click(object sender, RoutedEventArgs e)
    {
        MenuNotices.PlacementTarget = BoutonNotices;
        MenuNotices.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        MenuNotices.IsOpen = true;
    }

    private void MenuNotices_Opened(object sender, RoutedEventArgs e)
    {
        foreach (var item in MenuNotices.Items.OfType<MenuItem>()) item.IsEnabled = !_importEnCours;
        MenuCompleterSelection.IsEnabled = !_importEnCours && _vm.Selection != null;

        // Sous-menu : un élément par panier non vide.
        MenuCompleterPanier.Items.Clear();
        foreach (var panier in _vm.Paniers.Liste)
        {
            var p = panier;
            var item = new MenuItem { Header = $"{Raccourcir(p.Nom, 40)}  ({p.Lignes.Count} titre(s))", IsEnabled = p.Lignes.Count > 0 };
            item.Click += async (_, _) => await CompleterViaMoccamAsync(p.Lignes.Select(l => l.Livre).ToList(), $"du panier « {p.Nom} »");
            MenuCompleterPanier.Items.Add(item);
        }
        MenuCompleterPanier.IsEnabled = !_importEnCours && MenuCompleterPanier.Items.Count > 0;

        // Web services Moccam bloqués par le site (filtre anti-robots) : actions grisées, l'import de fichiers reste possible.
        if (!MoccamClient.WebServicesDisponibles)
            foreach (var item in new[] { MenuPanierMoccam, MenuCompleterSelection, MenuCompleterPanier })
            {
                item.IsEnabled = false;
                item.ToolTip = "Indisponible : Moccam bloque les appels des programmes (voir docs/MOCCAM.md)";
                ToolTipService.SetShowOnDisabled(item, true);
            }
    }

    private async void ImporterFichier_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Importer des notices UNIMARC (ISO 2709)",
            Filter = "Notices UNIMARC ISO 2709 (*.iso;*.mrc;*.pan;*.dat;*.txt)|*.iso;*.mrc;*.pan;*.dat;*.txt|Tous les fichiers (*.*)|*.*",
            Multiselect = false,
        };
        if (dlg.ShowDialog(this) != true) return;
        await ExecuterImportAsync(async () =>
        {
            var bilan = await _vm.ImporterFichierAsync(dlg.FileName);
            return bilan.Resume;
        });
    }

    private async void ImporterPanierMoccam_Click(object sender, RoutedEventArgs e)
    {
        if (ClientMoccamOuMessage() is not { } client) return;
        List<PanierMoccam>? paniers = null;
        await ExecuterImportAsync(async () =>
        {
            _vm.EtatSources = "Moccam : liste des paniers…";
            paniers = await client.ListerPaniersAsync();
            return null;
        });
        if (paniers == null) return; // erreur déjà affichée
        if (paniers.Count == 0)
        {
            MessageBox.Show(this, "Aucun panier dans le compte Moccam.", "Moccam", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (ChoisirPanier(paniers) is not { } choisi) return;
        await ExecuterImportAsync(async () =>
        {
            _vm.EtatSources = $"Moccam : import du panier « {choisi.Description} »…";
            var bilan = await _vm.ImporterPanierMoccamAsync(client, choisi, CancellationToken.None);
            return bilan.Resume;
        });
    }

    private async void CompleterSelectionMoccam_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selection is { } livre) await CompleterViaMoccamAsync(new[] { livre }, "sélectionné");
    }

    private async void CompleterPanierMoccam_Click(object sender, RoutedEventArgs e)
    {
        if (PanierDuMenu(sender) is { } panier)
            await CompleterViaMoccamAsync(panier.Lignes.Select(l => l.Livre).ToList(), $"du panier « {panier.Nom} »");
    }

    private async Task CompleterViaMoccamAsync(IReadOnlyList<Book> livres, string quoi)
    {
        if (_importEnCours) return;
        var avecEan = livres.Count(l => ServiceEnrichissement.Ean(l).Length > 0);
        if (avecEan == 0)
        {
            MessageBox.Show(this, "Aucun ISBN valide à rechercher.", "Moccam", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (ClientMoccamOuMessage() is not { } client) return;
        if (avecEan > 1)
        {
            var ok = MessageBox.Show(this,
                $"Demander à Moccam la notice de {avecEan} livre(s) {quoi} ?\n\n" +
                $"Une requête par seconde : environ {Math.Max(1, (avecEan + 59) / 60)} minute(s).\n" +
                "Selon Moccam, un ISBN qu'il ne connaît pas encore peut être ajouté à la liste de veille de votre compte.",
                "Compléter via Moccam", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (ok != MessageBoxResult.OK) return;
        }
        await ExecuterImportAsync(async () =>
        {
            var progression = new Progress<string>(m => _vm.EtatSources = m);
            var (bilan, inconnus) = await _vm.CompleterViaMoccamAsync(client, livres, progression, CancellationToken.None);
            return bilan.Resume + (inconnus > 0 ? $"\n{inconnus} livre(s) inconnu(s) de Moccam." : "");
        });
    }

    private void ExporterEans_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Exporter les EAN des livres affichés",
            Filter = "Fichier texte (*.txt)|*.txt",
            FileName = $"EAN {DateTime.Now:yyyy-MM-dd}.txt",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var n = _vm.ExporterEans(dlg.FileName);
            MessageBox.Show(this, $"{n} EAN exporté(s), un par ligne.", "Export des EAN", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Export impossible : {ex.Message}", "Export des EAN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private MoccamClient? ClientMoccamOuMessage()
    {
        MoccamClient? client = null;
        try { client = _vm.ClientMoccam(); }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, "Moccam", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        if (client != null) return client;
        if (MessageBox.Show(this, "Renseignez d'abord vos identifiants Moccam dans « Connexions ».\n\nOuvrir « Connexions » ?", "Moccam",
                MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            Connexions_Click(this, new RoutedEventArgs());
        return null;
    }

    /// <summary>Lance une opération d'import, affiche son bilan ou son erreur (sans jamais afficher le mot de passe).</summary>
    private async Task ExecuterImportAsync(Func<Task<string?>> operation)
    {
        if (_importEnCours) return;
        _importEnCours = true;
        BoutonNotices.IsEnabled = false;
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            var bilan = await operation();
            if (bilan != null)
                MessageBox.Show(this, bilan, "Import de notices", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (MoccamBloqueException ex)
        {
            Core.Storage.DossierDonnees.Journaliser("Moccam : appel bloqué par le filtre anti-robots du site.");
            MessageBox.Show(this, ex.Message, "Moccam", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (IdentifiantsRefusesException ex)
        {
            MessageBox.Show(this, ex.Message + "\n\nVérifiez-les dans « Connexions ».", "Moccam", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            var message = MoccamClient.Masquer(ex.Message);
            Core.Storage.DossierDonnees.Journaliser($"Import de notices impossible : {ex.GetType().Name} {message}");
            MessageBox.Show(this, $"Import impossible : {message}", "Import de notices", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _importEnCours = false;
            BoutonNotices.IsEnabled = true;
            Mouse.OverrideCursor = null;
            _vm.EtatSources = "";
        }
    }

    /// <summary>Petite fenêtre de choix d'un panier Moccam.</summary>
    private PanierMoccam? ChoisirPanier(List<PanierMoccam> paniers)
    {
        var liste = new ListBox { ItemsSource = paniers, DisplayMemberPath = nameof(PanierMoccam.Affichage), Height = 260, SelectedIndex = 0 };
        var ok = new Button { Content = "Importer", IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0) };
        var annuler = new Button { Content = "Annuler", IsCancel = true, Padding = new Thickness(14, 4, 14, 4) };
        var boutons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        boutons.Children.Add(ok);
        boutons.Children.Add(annuler);
        var contenu = new StackPanel { Margin = new Thickness(14) };
        contenu.Children.Add(new TextBlock { Text = "Panier Moccam à importer :", Margin = new Thickness(0, 0, 0, 6) });
        contenu.Children.Add(liste);
        contenu.Children.Add(boutons);
        var fenetre = new Window
        {
            Title = "Importer un panier Moccam", Owner = this, Width = 460, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Content = contenu, FontFamily = FontFamily, FontSize = 13,
        };
        ok.Click += (_, _) => fenetre.DialogResult = liste.SelectedItem != null;
        liste.MouseDoubleClick += (_, _) => { if (liste.SelectedItem != null) fenetre.DialogResult = true; };
        return fenetre.ShowDialog() == true ? liste.SelectedItem as PanierMoccam : null;
    }
}

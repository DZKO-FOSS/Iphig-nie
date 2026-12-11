// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Navigation;

namespace BnfNouveautes.App;

/// <summary>Fenêtre « À propos » : version, copyright et avis de licence AGPL v3.</summary>
public partial class AProposWindow : Window
{
    /// <summary>Adresse publique du code source (dépôt GitHub). Vide : la fenêtre affiche « à venir ».</summary>
    public const string UrlCodeSource = "https://github.com/DZKO-FOSS/Iphig-nie";

    private const string UrlLicence = "https://www.gnu.org/licenses/agpl-3.0.html";

    /// <param name="comparatif">Comparatif Sudoc / BnF affiché en arc-en-ciel (null : rien à comparer).</param>
    public AProposWindow(string? comparatif = null)
    {
        InitializeComponent();
        if (!string.IsNullOrEmpty(comparatif))
        {
            Comparatif.Text = comparatif;
            Comparatif.Visibility = Visibility.Visible;
            DecalageArcEnCiel.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(0, 300, TimeSpan.FromSeconds(3)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        var assembly = Assembly.GetExecutingAssembly();
        var produit = assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "Iphigénie";
        var version = assembly.GetName().Version;
        NomVersion.Text = $"{produit} – version {version?.ToString(3)}";

        // Fichier LICENSE copié à côté de l'exécutable ; sinon, le texte sur le site de GNU.
        var fichier = Path.Combine(AppContext.BaseDirectory, "LICENSE");
        var licence = File.Exists(fichier) ? new Uri(fichier) : new Uri(UrlLicence);
        LienLicence.NavigateUri = licence;
        TexteLienLicence.Text = licence.IsFile ? "GNU AGPL v3 (fichier LICENSE)" : UrlLicence;
        LienLicence.ToolTip = licence.IsFile ? fichier : UrlLicence;

        if (Uri.TryCreate(UrlCodeSource, UriKind.Absolute, out var source))
        {
            LienSource.NavigateUri = source;
            TexteLienSource.Text = UrlCodeSource;
            SourceAVenir.Text = "";
        }
    }

    private void Lien_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        if (e.Uri.IsFile)
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{e.Uri.LocalPath}\"") { UseShellExecute = false });
        else
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }
}

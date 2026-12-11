// SPDX-License-Identifier: AGPL-3.0-or-later
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using BnfNouveautes.App.ViewModels;
using BnfNouveautes.Core.Enrichissement;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.App;

/// <summary>
/// Fenêtre « Connexions » : clé d'API Google Books et identifiants Moccam, enregistrés dans le Gestionnaire d'identifiants Windows.
/// Les secrets ne sont jamais réaffichés en clair, ni écrits dans le journal.
/// </summary>
public partial class ConnexionsWindow : Window
{
    /// <summary>EAN servant au test de la clé Google (livre de la Bibliographie nationale présent dans Google Books).</summary>
    private const string EanTest = "9782070612758";

    private readonly MainViewModel _vm;

    public ConnexionsWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        AdresseMoccam.Text = vm.AdresseMoccam.Length > 0 ? vm.AdresseMoccam : MoccamClient.AdresseParDefaut;
        // Web services Moccam bloqués par le site : section grisée, avec l'explication au-dessus.
        ZoneMoccam.IsEnabled = MoccamClient.WebServicesDisponibles;
        ZoneMoccam.Opacity = MoccamClient.WebServicesDisponibles ? 1 : 0.5;
        NoteMoccamIndisponible.Visibility = MoccamClient.WebServicesDisponibles ? Visibility.Collapsed : Visibility.Visible;
        AfficherEtats();
    }

    private void AfficherEtats()
    {
        var google = CoffreIdentifiants.EssayerLire(CoffreIdentifiants.CibleGoogle);
        EtatGoogle.Text = google is { Secret.Length: > 0 }
            ? $"Clé enregistrée : {CoffreIdentifiants.Masquer(google.Secret)}"
            : Environment.GetEnvironmentVariable(GoogleBooksClient.VariableCle) is { Length: > 0 }
                ? $"Pas de clé enregistrée ici ; la clé de la variable {GoogleBooksClient.VariableCle} est utilisée."
                : "Aucune clé : accès anonyme (quota commun).";

        var moccam = CoffreIdentifiants.EssayerLire(CoffreIdentifiants.CibleMoccam);
        if (moccam is { Utilisateur.Length: > 0 })
        {
            LoginMoccam.Text = moccam.Utilisateur;
            EtatMoccam.Text = $"Identifiants enregistrés pour « {moccam.Utilisateur} » (mot de passe masqué).";
        }
        else EtatMoccam.Text = "Aucun identifiant enregistré.";
    }

    private static string Erreur(Exception ex) => ex switch
    {
        Win32Exception w => $"{w.Message} (code {w.NativeErrorCode})",
        _ => ex.Message,
    };

    // ---------- Google Books ----------

    private void EnregistrerGoogle_Click(object sender, RoutedEventArgs e)
    {
        var cle = CleGoogle.Password.Trim();
        if (cle.Length == 0) { EtatGoogle.Text = "Saisissez la clé avant d'enregistrer."; return; }
        try
        {
            CoffreIdentifiants.Ecrire(CoffreIdentifiants.CibleGoogle, "", cle);
            CleGoogle.Clear();
            _vm.ChangerCleGoogle(cle);
            AfficherEtats();
        }
        catch (Exception ex) { EtatGoogle.Text = "Enregistrement impossible : " + Erreur(ex); }
    }

    private async void TesterGoogle_Click(object sender, RoutedEventArgs e)
    {
        var cle = CleGoogle.Password.Trim();
        if (cle.Length == 0) cle = CoffreIdentifiants.EssayerLire(CoffreIdentifiants.CibleGoogle)?.Secret ?? "";
        var bouton = (Button)sender;
        bouton.IsEnabled = false;
        EtatGoogle.Text = "Test en cours…";
        try
        {
            // Limiteur à part : une pause due au quota anonyme ne doit pas bloquer le test d'une clé.
            using var client = new GoogleBooksClient(cle) { Limiteur = new Limiteur("Google Books (test)", 1) };
            var chrono = Stopwatch.StartNew();
            var d = await client.ChercherAsync(EanTest);
            EtatGoogle.Text = (client.AvecCle ? "OK, clé acceptée" : "OK, accès anonyme")
                + $" ({chrono.ElapsedMilliseconds} ms, livre de test {(d.Statut == StatutRecherche.Trouve ? "trouvé" : "non trouvé")}).";
        }
        catch (SourceIndisponibleException ex) { EtatGoogle.Text = "Quota dépassé : " + ex.Message; }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Forbidden)
        {
            EtatGoogle.Text = "Clé refusée par Google (clé invalide, ou Books API non activée dans le projet).";
        }
        catch (Exception ex) { EtatGoogle.Text = "Échec : " + Erreur(ex); }
        finally { bouton.IsEnabled = true; }
    }

    private void EffacerGoogle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CoffreIdentifiants.Effacer(CoffreIdentifiants.CibleGoogle);
            CleGoogle.Clear();
            _vm.ChangerCleGoogle(null);
            AfficherEtats();
        }
        catch (Exception ex) { EtatGoogle.Text = "Suppression impossible : " + Erreur(ex); }
    }

    // ---------- Moccam ----------

    private void AdresseMoccam_TextChanged(object sender, TextChangedEventArgs e) =>
        AvertissementHttp.Visibility = AdresseMoccam.Text.Trim().StartsWith("http:", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible : Visibility.Collapsed;

    private void EnregistrerMoccam_Click(object sender, RoutedEventArgs e)
    {
        var login = LoginMoccam.Text.Trim();
        var mdp = MotDePasseMoccam.Password;
        if (!Uri.TryCreate(AdresseMoccam.Text.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
        {
            EtatMoccam.Text = "Adresse invalide (elle doit commencer par https:// ou http://).";
            return;
        }
        _vm.ChangerAdresseMoccam(AdresseMoccam.Text.Trim() == MoccamClient.AdresseParDefaut ? "" : AdresseMoccam.Text.Trim());
        if (login.Length == 0 || mdp.Length == 0)
        {
            EtatMoccam.Text = "Adresse enregistrée. Saisissez l'identifiant et le mot de passe pour les enregistrer.";
            return;
        }
        try
        {
            CoffreIdentifiants.Ecrire(CoffreIdentifiants.CibleMoccam, login, mdp);
            MotDePasseMoccam.Clear();
            AfficherEtats();
        }
        catch (Exception ex) { EtatMoccam.Text = "Enregistrement impossible : " + Erreur(ex); }
    }

    private async void TesterMoccam_Click(object sender, RoutedEventArgs e)
    {
        // Identifiants saisis, sinon ceux enregistrés.
        var enregistre = CoffreIdentifiants.EssayerLire(CoffreIdentifiants.CibleMoccam);
        var login = LoginMoccam.Text.Trim().Length > 0 ? LoginMoccam.Text.Trim() : enregistre?.Utilisateur ?? "";
        var mdp = MotDePasseMoccam.Password.Length > 0 ? MotDePasseMoccam.Password : enregistre?.Secret ?? "";
        if (login.Length == 0 || mdp.Length == 0) { EtatMoccam.Text = "Saisissez l'identifiant et le mot de passe."; return; }

        BoutonTesterMoccam.IsEnabled = false;
        EtatMoccam.Text = "Test en cours…";
        try
        {
            var client = new MoccamClient(login, mdp, AdresseMoccam.Text);
            var chrono = Stopwatch.StartNew();
            var paniers = await client.ListerPaniersAsync();
            EtatMoccam.Text = $"OK, {paniers.Count} panier(s) ({chrono.ElapsedMilliseconds} ms)."
                + (client.EnClair ? " Attention : connexion en http, identifiants transmis en clair." : "");
        }
        catch (MoccamBloqueException ex) { EtatMoccam.Text = ex.Message; }
        catch (IdentifiantsRefusesException ex) { EtatMoccam.Text = ex.Message; }
        catch (Exception ex) { EtatMoccam.Text = "Échec : " + MoccamClient.Masquer(Erreur(ex)); }
        finally { BoutonTesterMoccam.IsEnabled = true; }
    }

    private void EffacerMoccam_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CoffreIdentifiants.Effacer(CoffreIdentifiants.CibleMoccam);
            LoginMoccam.Clear();
            MotDePasseMoccam.Clear();
            AfficherEtats();
        }
        catch (Exception ex) { EtatMoccam.Text = "Suppression impossible : " + Erreur(ex); }
    }

    private void Lien_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void Fermer_Click(object sender, RoutedEventArgs e) => Close();
}

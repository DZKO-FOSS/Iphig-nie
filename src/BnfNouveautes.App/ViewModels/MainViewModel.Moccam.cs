// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Text;
using BnfNouveautes.Core.Enrichissement;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.App.ViewModels;

/// <summary>
/// Notices importées : fichiers UNIMARC ISO 2709 (exports Moccam ou autres) et web services Moccam.
/// Les livres déjà présents sont complétés (champs vides seulement), les autres ajoutés à la liste avec la source « Moccam ».
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Adresse des web services Moccam (préférences) ; vide : adresse par défaut.</summary>
    public string AdresseMoccam { get; private set; } = "";

    public void ChangerAdresseMoccam(string adresse)
    {
        AdresseMoccam = adresse.Trim();
        EnregistrerPreferences();
    }

    /// <summary>Client Moccam avec les identifiants du Gestionnaire d'identifiants Windows, ou null s'ils ne sont pas renseignés.</summary>
    public MoccamClient? ClientMoccam()
    {
        var id = CoffreIdentifiants.EssayerLire(CoffreIdentifiants.CibleMoccam);
        return id is { Utilisateur.Length: > 0, Secret.Length: > 0 } ? new MoccamClient(id.Utilisateur, id.Secret, AdresseMoccam) : null;
    }

    /// <summary>Importe un fichier de notices UNIMARC (ISO 2709).</summary>
    public async Task<BilanImport> ImporterFichierAsync(string chemin)
    {
        var octets = await File.ReadAllBytesAsync(chemin);
        var bilan = await ImporterAsync(new[] { octets });
        DossierDonnees.Journaliser($"Import du fichier {Path.GetFileName(chemin)} : {bilan.Resume}");
        return bilan;
    }

    /// <summary>Importe les notices d'un panier du compte Moccam.</summary>
    public async Task<BilanImport> ImporterPanierMoccamAsync(MoccamClient client, PanierMoccam panier, CancellationToken ct)
    {
        var chrono = Stopwatch.StartNew();
        var fichiers = await client.ExporterPanierAsync(panier.Id, ct);
        var bilan = await ImporterAsync(fichiers);
        DossierDonnees.Journaliser($"Import du panier Moccam {panier.Id} ({fichiers.Count} fichier(s), {chrono.Elapsed.TotalSeconds:0} s) : {bilan.Resume}");
        return bilan;
    }

    /// <summary>
    /// Demande à Moccam la notice de chaque livre (une requête par seconde) puis complète les notices.
    /// Les livres inconnus de Moccam sont comptés à part.
    /// </summary>
    public async Task<(BilanImport Bilan, int Inconnus)> CompleterViaMoccamAsync(MoccamClient client, IReadOnlyList<Book> livres,
        IProgress<string> progression, CancellationToken ct)
    {
        var chrono = Stopwatch.StartNew();
        var eans = livres.Select(ServiceEnrichissement.Ean).Where(e => e.Length > 0).Distinct().ToList();
        var fichiers = new List<byte[]>();
        int inconnus = 0;
        for (int i = 0; i < eans.Count; i++)
        {
            progression.Report($"Moccam : notice {i + 1} / {eans.Count}…");
            if (await client.ExporterEanAsync(eans[i], ct) is { } f) fichiers.Add(f);
            else inconnus++;
        }
        var bilan = await ImporterAsync(fichiers);
        DossierDonnees.Journaliser($"Compléments Moccam pour {eans.Count} livre(s) en {chrono.Elapsed.TotalSeconds:0} s : {bilan.Resume} {inconnus} inconnu(s) de Moccam.");
        return (bilan, inconnus);
    }

    private async Task<BilanImport> ImporterAsync(IEnumerable<byte[]> fichiers)
    {
        var bnf = _bnf;
        var service = _service;
        var externes = _externes;
        var bilan = await Task.Run(() =>
        {
            var livres = new List<Book>();
            int lues = 0, ignorees = 0;
            foreach (var f in fichiers)
            {
                var l = Iso2709.Lire(f, Sources.Moccam);
                livres.AddRange(l.Livres);
                lues += l.NoticesLues;
                ignorees += l.NoticesIgnorees;
            }
            var b = ImportNotices.Importer(new LectureIso2709(livres, lues, ignorees), bnf, externes, service, DateTime.Now);
            _storeExternes.Enregistrer(externes);
            return b;
        });
        EnregistrerComplements();
        // Les livres Moccam s'affichent même si les sources Sudoc / Google Books sont désactivées.
        await RafraichirListeAsync();
        return bilan;
    }

    /// <summary>EAN des livres affichés, un par ligne (pour un import par lot dans Moccam ou un autre outil).</summary>
    public int ExporterEans(string chemin)
    {
        var eans = Livres.Select(l => ServiceEnrichissement.Ean(l) is { Length: > 0 } e ? e : l.Isbn.Replace("-", ""))
                         .Where(e => e.Length > 0).Distinct().ToList();
        File.WriteAllText(chemin, string.Join("\r\n", eans) + "\r\n", new UTF8Encoding(false));
        return eans.Count;
    }
}

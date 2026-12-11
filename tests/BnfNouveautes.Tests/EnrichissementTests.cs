// SPDX-License-Identifier: AGPL-3.0-or-later
using BnfNouveautes.Core.Enrichissement;
using BnfNouveautes.Core.Models;
using Xunit;

namespace BnfNouveautes.Tests;

public class EnrichissementTests
{
    private static string Echantillon(string nom) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", nom));

    // ---------- Sudoc (réponses réelles enregistrées le 10/12/2026) ----------

    [Fact]
    public void Sudoc_isbn2ppn_donne_le_PPN()
    {
        Assert.Equal("299640426", SudocClient.PpnDepuisIsbn2ppn(Echantillon("sudoc-isbn2ppn.json")));
        // Notice sans exemplaire, et réponse à plusieurs PPN (tableau) : le premier avec exemplaires est préféré.
        Assert.Equal("301815895", SudocClient.PpnDepuisIsbn2ppn("""{"sudoc":{"query":{"isbn":"x","resultNoHolding":{"ppn":"301815895"}}}}"""));
        Assert.Equal("2", SudocClient.PpnDepuisIsbn2ppn("""{"sudoc":{"query":{"result":[{"ppn":"2"},{"ppn":"3"}],"resultNoHolding":{"ppn":"1"}}}}"""));
        Assert.Null(SudocClient.PpnDepuisIsbn2ppn("""{"sudoc":{}}"""));
    }

    [Fact]
    public void Sudoc_notice_resume_pages_prix_et_bibliotheques()
    {
        var d = SudocClient.LireNotice(Echantillon("sudoc-notice.xml"));
        Assert.Equal(StatutRecherche.Trouve, d.Statut);
        Assert.StartsWith("La violence, le combat", d.Resume);
        Assert.Equal(126, d.Pages);
        Assert.Equal(21.50m, d.PrixEuros);
        Assert.Equal(4, d.Bibliotheques); // 4 bibliothèques (zone 930, RCR distincts)
        Assert.Contains("Femmes -- Histoire", d.Sujets);
    }

    [Fact]
    public void Sudoc_SRU_lit_les_livres_decouverts()
    {
        var (total, livres) = DecouverteSudoc.LirePage(Echantillon("sudoc-sru.xml"));
        Assert.Equal(3040, total);
        Assert.Equal(6, livres.Count);
        var premier = livres[0];
        Assert.Equal(Sources.Sudoc, premier.Origine);
        Assert.Equal("301726752", premier.RecordId);
        Assert.Equal("9791097497873", premier.Ean);
        Assert.Equal(new DateTime(2026, 11, 26), premier.DateNotice);
        Assert.Equal(21m, premier.PrixEuros);
        Assert.Equal("https://www.sudoc.fr/301726752", premier.UrlNotice);
        Assert.All(livres, l => Assert.True(l.Titre.Length > 0));
    }

    [Fact]
    public void Decouverte_garde_les_livres_recents_absents_de_la_BnF()
    {
        var (_, livres) = DecouverteSudoc.LirePage(Echantillon("sudoc-sru.xml"));
        var dejaBnf = new HashSet<string> { "9791041985142" };
        var retenus = livres.Where(l => DecouverteSudoc.ARetenir(l, new DateTime(2026, 9, 1), dejaBnf)).Select(l => l.Ean).ToList();
        Assert.Contains("9791097497873", retenus);      // 26/11/2026
        Assert.DoesNotContain("9791041985142", retenus); // déjà à la BnF
        Assert.DoesNotContain(retenus, e => livres.First(l => l.Ean == e).DateNotice < new DateTime(2026, 9, 1));
    }

    /// <summary>Faux Sudoc : la tranche 979-10 renvoie la page enregistrée, toutes les autres sont vides.</summary>
    private sealed class FauxSudoc : HttpMessageHandler
    {
        public readonly List<string> Appels = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = Uri.UnescapeDataString(request.RequestUri!.ToString());
            Appels.Add(url);
            var xml = url.Contains("isb=97910*") && url.Contains("startRecord=1&")
                ? Echantillon("sudoc-sru.xml")
                : "<searchRetrieveResponse><numberOfRecords>0</numberOfRecords></searchRetrieveResponse>";
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(xml) });
        }
    }

    [Fact]
    public async Task Decouverte_interrompue_reprend_a_la_tranche_suivante()
    {
        var depuis = new DateTime(2026, 9, 1);
        var aujourdhui = new DateTime(2026, 12, 11);
        var eansBnf = new HashSet<string> { "9791041985142" };

        // 1re découverte : l'application est fermée après la 4e tranche (978-2-3…).
        var faux1 = new FauxSudoc();
        var decouverte1 = new DecouverteSudoc(new HttpClient(faux1)) { PauseEntreAppels = TimeSpan.Zero };
        using var cts = new CancellationTokenSource();
        EtatDecouverte? sauve = null;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decouverte1.DecouvrirAsync(depuis, eansBnf, aujourdhui, null, cts.Token,
            apresTranche: etat => { sauve = etat; if (etat.Tranche == 3) cts.Cancel(); }));
        Assert.NotNull(sauve);
        Assert.Equal(2026, sauve!.Annee);
        Assert.Equal(3, sauve.Tranche);
        Assert.DoesNotContain(faux1.Appels, u => u.Contains("isb=97825*"));

        // Le point de reprise survit à un enregistrement sur disque.
        var fichier = Path.Combine(Path.GetTempPath(), $"externes-{Guid.NewGuid():N}.json");
        try
        {
            var store = new StoreLivresExternes(fichier);
            store.Enregistrer(new LivresExternes { SudocEnCours = sauve });
            var relu = store.Charger().SudocEnCours;
            Assert.NotNull(relu);

            // 2e lancement : reprise à la tranche 978-2-4…, sans relire les tranches déjà faites.
            var faux2 = new FauxSudoc();
            var decouverte2 = new DecouverteSudoc(new HttpClient(faux2)) { PauseEntreAppels = TimeSpan.Zero };
            var trouves = await decouverte2.DecouvrirAsync(depuis, eansBnf, aujourdhui, reprise: relu);
            Assert.DoesNotContain(faux2.Appels, u => u.Contains("isb=97820*") || u.Contains("isb=97823*"));
            Assert.Contains(faux2.Appels, u => u.Contains("isb=97824*"));
            Assert.Contains(trouves, l => l.Ean == "9791097497873");
            Assert.DoesNotContain(trouves, l => l.Ean == "9791041985142");
        }
        finally
        {
            File.Delete(fichier);
        }
    }

    [Fact]
    public void Livres_d_une_decouverte_en_cours_sont_affiches()
    {
        var externes = new LivresExternes
        {
            SudocEnCours = new EtatDecouverte { Trouves = { new Book { Ean = "9791097497873", Origine = Sources.Sudoc } } },
        };
        Assert.Contains(externes.Tous, l => l.Ean == "9791097497873");
    }

    [Fact]
    public void Requete_Sudoc_par_tranche_d_ISBN()
    {
        Assert.Equal("apu=2026 and tdo=b and lan=fre and isb=97822*", DecouverteSudoc.Requete(2026, "97822"));
        Assert.Contains("97910", DecouverteSudoc.Tranches);
        Assert.Equal(11, DecouverteSudoc.Tranches.Length);
        Assert.Contains("recordSchema=unimarc", DecouverteSudoc.Url("q", 201, 200));
    }

    [Theory]
    [InlineData("843.92", "Romans", "803")]
    [InlineData("841", "", "801")]
    [InlineData("944.08", "", "944")]
    [InlineData("945.1", "", "940")]
    [InlineData("", "Romans", "803")]
    [InlineData("741.5", "Bandes dessinées", "805")]
    [InlineData("", "", "")]
    public void Rubrique_BnF_deduite_de_la_Dewey(string dewey, string forme, string attendu) =>
        Assert.Equal(attendu, SudocClient.CadreDepuisDewey(dewey, forme.Length > 0 ? new[] { forme } : Array.Empty<string>()));

    // ---------- Google Books ----------
    // Aucune réponse réelle n'a pu être enregistrée : sans clé, le quota partagé de Google était épuisé (429)
    // les 10 et 11/12/2026. Cette réponse suit le format documenté de l'API « volumes ».

    private const string ReponseGoogle = """
        {"kind":"books#volumes","totalItems":1,"items":[{"id":"AbC123","volumeInfo":{"title":"Titre","publishedDate":"2026-10-02",
        "description":"Un résumé Google.","pageCount":312,"categories":["Fiction"],"language":"fr",
        "imageLinks":{"smallThumbnail":"http://books.google.com/x?id=1&zoom=5&edge=curl","thumbnail":"http://books.google.com/x?id=1&zoom=1&edge=curl"}},
        "saleInfo":{"country":"FR","saleability":"FOR_SALE","listPrice":{"amount":22.9,"currencyCode":"EUR"}}}]}
        """;

    [Fact]
    public void Google_Books_lit_resume_pages_categories_prix()
    {
        var d = GoogleBooksClient.Lire(ReponseGoogle);
        Assert.Equal(StatutRecherche.Trouve, d.Statut);
        Assert.Equal("AbC123", d.Identifiant);
        Assert.Equal("Un résumé Google.", d.Resume);
        Assert.Equal(312, d.Pages);
        Assert.Equal(new[] { "Fiction" }, d.Categories);
        Assert.Equal(22.9m, d.PrixEuros);
        Assert.Equal("https://books.google.com/x?id=1&zoom=1", d.Vignette);
        Assert.Equal(StatutRecherche.Absent, GoogleBooksClient.Lire("""{"kind":"books#volumes","totalItems":0}""").Statut);
    }

    [Fact]
    public void Quota_Google_renouvele_a_minuit_heure_du_Pacifique()
    {
        // 10/12/2026 21:00 UTC = 13:00 à Los Angeles : renouvellement le 11/12 à 00:05 PST = 08:05 UTC.
        var r = GoogleBooksClient.RenouvellementQuota(new DateTime(2026, 12, 10, 21, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 12, 11, 8, 5, 0, DateTimeKind.Utc), r.ToUniversalTime());
    }

    // ---------- Compléments : jamais d'écrasement de la BnF ----------

    private static Book LivreBnf(string resume = "", decimal? prix = null, string description = "") =>
        new() { Ean = "9791028538569", Titre = "T", Resume = resume, PrixEuros = prix, Description = description };

    private static Complement ComplementComplet() => new()
    {
        Ean = "9791028538569",
        Sudoc = new DonneesSource { Statut = StatutRecherche.Trouve, Resume = "Résumé Sudoc", Pages = 126, PrixEuros = 21.5m, Bibliotheques = 4, Sujets = { "Femmes -- Histoire" } },
        Google = new DonneesSource { Statut = StatutRecherche.Trouve, Resume = "Résumé Google", Pages = 130, PrixEuros = 22m, Categories = { "History" } },
    };

    [Fact]
    public void Les_complements_ne_remplissent_que_les_champs_vides_Sudoc_d_abord()
    {
        var livre = LivreBnf();
        livre.Complement = ComplementComplet();
        var ajouts = livre.Ajouts.ToDictionary(a => a.Champ);
        Assert.Equal(("Résumé Sudoc", Sources.Sudoc), (ajouts[Champs.Resume].Valeur, ajouts[Champs.Resume].Source));
        Assert.Equal(("126", Sources.Sudoc), (ajouts[Champs.Pages].Valeur, ajouts[Champs.Pages].Source));
        Assert.Equal(Sources.Sudoc, ajouts[Champs.Prix].Source);
        Assert.Equal(Sources.GoogleBooks, ajouts[Champs.Categories].Source);
        Assert.Equal("4", ajouts[Champs.Bibliotheques].Valeur);
        Assert.Equal(21.5m, livre.PrixAffiche);
        Assert.Equal("Résumé Sudoc", livre.ResumeAffiche);
        Assert.Equal("BnF + Sudoc + Google Books", livre.SourcesAffichage);
        Assert.Equal(4, livre.BibliothequesSudoc);
    }

    [Fact]
    public void Une_donnee_BnF_n_est_jamais_remplacee()
    {
        var livre = LivreBnf(resume: "Résumé BnF", prix: 19m, description: "1 vol. (250 p.)");
        livre.Complement = ComplementComplet();
        Assert.DoesNotContain(livre.Ajouts, a => a.Champ is Champs.Resume or Champs.Prix or Champs.Pages);
        Assert.Equal("Résumé BnF", livre.ResumeAffiche);
        Assert.Equal(19m, livre.PrixAffiche);
        Assert.Equal(250, livre.PagesNotice);
        Assert.Equal("Résumé BnF", livre.Resume);
    }

    [Fact]
    public void Le_livre_signale_l_arrivee_de_ses_complements()
    {
        var livre = LivreBnf();
        var notifie = false;
        livre.PropertyChanged += (_, _) => notifie = true;
        livre.Complement = ComplementComplet();
        Assert.True(notifie);
    }

    // ---------- Service : délais de revérification, erreurs, quotas ----------

    [Fact]
    public async Task Le_service_consulte_les_sources_puis_attend_les_delais()
    {
        int appelsSudoc = 0, appelsGoogle = 0;
        var maintenant = new DateTime(2026, 12, 11, 10, 0, 0);
        var service = new ServiceEnrichissement(new(),
            (_, _) => { appelsSudoc++; return Task.FromResult(new DonneesSource { Statut = StatutRecherche.Absent }); },
            (_, _) => { appelsGoogle++; return Task.FromResult(new DonneesSource { Statut = StatutRecherche.Trouve, Resume = "G" }); })
        { Maintenant = () => maintenant };
        var livre = LivreBnf();

        Assert.True(service.AConsulter(livre));
        var c = await service.EnrichirAsync(livre);
        Assert.Equal((1, 1), (appelsSudoc, appelsGoogle));
        Assert.Equal(StatutRecherche.Absent, c!.Sudoc!.Statut);
        Assert.False(service.AConsulter(livre));

        maintenant = maintenant.AddDays(15); // Sudoc « absent » revu après 14 jours ; Google « trouvé » après 90
        Assert.True(service.AConsulter(livre));
        await service.EnrichirAsync(livre);
        Assert.Equal((2, 1), (appelsSudoc, appelsGoogle));
    }

    [Fact]
    public async Task Un_quota_depasse_est_note_en_erreur_sans_perdre_les_donnees_connues()
    {
        var maintenant = new DateTime(2026, 12, 11, 10, 0, 0);
        var complements = new Dictionary<string, Complement> { ["9791028538569"] = ComplementComplet() };
        complements["9791028538569"].Google!.Date = maintenant.AddDays(-100);
        complements["9791028538569"].Sudoc!.Date = maintenant;
        var service = new ServiceEnrichissement(complements, null,
            (_, _) => throw new SourceIndisponibleException("quota quotidien dépassé", maintenant.AddHours(1)))
        { Maintenant = () => maintenant };

        var c = await service.EnrichirAsync(LivreBnf());
        Assert.Equal(StatutRecherche.Trouve, c!.Google!.Statut);   // données gardées
        Assert.Equal("Résumé Google", c.Google.Resume);
        Assert.Contains("quota", c.Google.Erreur);

        var sansDonnees = new ServiceEnrichissement(new(), null,
            (_, _) => throw new SourceIndisponibleException("quota", maintenant)) { Maintenant = () => maintenant };
        var c2 = await sansDonnees.EnrichirAsync(LivreBnf());
        Assert.Equal(StatutRecherche.Erreur, c2!.Google!.Statut);
        maintenant = maintenant.AddMinutes(61);
        Assert.True(sansDonnees.AConsulter(LivreBnf()));            // nouvel essai après une heure
    }

    [Fact]
    public void Sans_EAN_valide_rien_n_est_cherche()
    {
        var service = new ServiceEnrichissement(new(), (_, _) => Task.FromResult(new DonneesSource()), null);
        Assert.False(service.AConsulter(new Book { Isbn = "2-07-036822-X" })); // ISBN-10 sans EAN
        Assert.Equal("9782070368228", ServiceEnrichissement.Ean(new Book { Isbn = "978-2-07-036822-8" }));
    }

    [Fact]
    public async Task Limiteur_pause_apres_un_refus_puis_reprend()
    {
        var t = new DateTime(2026, 12, 11, 10, 0, 0);
        var limiteur = new Limiteur("Test", 1000) { Maintenant = () => t };
        var ex = limiteur.Refus("429");
        Assert.Equal(t.AddSeconds(30), ex.ReessayerApres);
        await Assert.ThrowsAsync<SourceIndisponibleException>(() => limiteur.AttendreAsync(default));
        t = t.AddSeconds(31);
        await limiteur.AttendreAsync(default);
        Assert.Equal(t.AddSeconds(60), limiteur.Refus("429").ReessayerApres); // deuxième refus : pause doublée
    }

    // ---------- Fusion BnF + sources externes, stockage ----------

    [Fact]
    public void Fusion_par_EAN_la_BnF_prime_et_pas_de_doublon()
    {
        var bnf = new List<Book>
        {
            new() { Ean = "9791000000001", Titre = "BnF 1", DateNotice = new DateTime(2026, 12, 1) },
            new() { Ean = "9791000000002", Titre = "BnF 2", DateNotice = new DateTime(2026, 11, 1) },
        };
        var externes = new[]
        {
            new Book { Ean = "9791000000002", Titre = "Sudoc doublon", Origine = Sources.Sudoc, DateNotice = new DateTime(2026, 12, 5) },
            new Book { Ean = "9791000000003", Titre = "Sudoc seul", Origine = Sources.Sudoc, DateNotice = new DateTime(2026, 11, 15) },
            new Book { Ean = "979-10-00000-00-3", Titre = "Doublon importé", Origine = "Moccam" },
            new Book { Isbn = "", Titre = "Sans EAN", Origine = Sources.Sudoc },
        };
        var r = FusionSources.Fusionner(bnf, externes);
        Assert.Equal(new[] { "BnF 1", "Sudoc seul", "BnF 2" }, r.Select(l => l.Titre));
    }

    [Fact]
    public void Stockage_des_complements_et_des_livres_externes()
    {
        var dossier = Path.Combine(Path.GetTempPath(), $"bnf-enr-{Guid.NewGuid():N}");
        try
        {
            var store = new StoreComplements(Path.Combine(dossier, "enrichissements.json"));
            store.Enregistrer(new[] { ComplementComplet() });
            var relu = store.Charger();
            Assert.Equal(4, relu["9791028538569"].Sudoc!.Bibliotheques);
            Assert.Contains("Résumé Sudoc", File.ReadAllText(store.Chemin)); // accents lisibles

            var ext = new StoreLivresExternes(Path.Combine(dossier, "livres-externes.json"));
            ext.Enregistrer(new LivresExternes { DerniereDecouverteSudoc = new DateTime(2026, 12, 11), Sudoc = { new Book { Ean = "9791000000003", Origine = Sources.Sudoc } } });
            var lus = ext.Charger();
            Assert.Equal(Sources.Sudoc, Assert.Single(lus.Tous).Origine);

            File.WriteAllText(store.Chemin, "{ abîmé");
            Assert.Empty(store.Charger());
        }
        finally
        {
            if (Directory.Exists(dossier)) Directory.Delete(dossier, true);
        }
    }

    [Fact]
    public void Un_ancien_catalogue_sans_origine_est_considere_BnF()
    {
        var livre = System.Text.Json.JsonSerializer.Deserialize<Book>("""{"Ark":"ark:/12148/cb1","Titre":"T"}""")!;
        Assert.Equal(Sources.Bnf, livre.OrigineEffective);
        Assert.Equal("https://catalogue.bnf.fr/ark:/12148/cb1", livre.UrlNotice);
        Assert.Equal("BnF", livre.SourcesAffichage);
    }
}

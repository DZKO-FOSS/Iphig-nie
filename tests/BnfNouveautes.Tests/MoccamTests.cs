// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Xml.Linq;
using BnfNouveautes.Core.Enrichissement;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;
using Xunit;

namespace BnfNouveautes.Tests;

/// <summary>Import de notices UNIMARC ISO 2709 (fichiers, Moccam), web service Moccam (sans connexion) et coffre des identifiants.</summary>
public class MoccamTests
{
    private static XElement NoticeSudoc()
    {
        var doc = XDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "sudoc-notice.xml")));
        return doc.Root!.Name.LocalName == "record" ? doc.Root : doc.Descendants().First(e => e.Name.LocalName == "record");
    }

    private static XElement Notice(string ean, string titre, string? resume = null, string? prix = null)
    {
        var r = new XElement("record", new XElement("leader", "00000nam0 22000001i 450 "),
            new XElement("controlfield", new XAttribute("tag", "001"), "M" + ean),
            new XElement("datafield", new XAttribute("tag", "010"), new XAttribute("ind1", " "), new XAttribute("ind2", " "),
                new XElement("subfield", new XAttribute("code", "a"), ean),
                prix == null ? null : new XElement("subfield", new XAttribute("code", "d"), prix)),
            new XElement("datafield", new XAttribute("tag", "101"), new XAttribute("ind1", "0"), new XAttribute("ind2", " "),
                new XElement("subfield", new XAttribute("code", "a"), "fre")),
            new XElement("datafield", new XAttribute("tag", "200"), new XAttribute("ind1", "1"), new XAttribute("ind2", " "),
                new XElement("subfield", new XAttribute("code", "a"), titre)),
            new XElement("datafield", new XAttribute("tag", "214"), new XAttribute("ind1", " "), new XAttribute("ind2", "0"),
                new XElement("subfield", new XAttribute("code", "c"), "Éditions Test"),
                new XElement("subfield", new XAttribute("code", "d"), "2026")));
        if (resume != null)
            r.Add(new XElement("datafield", new XAttribute("tag", "330"), new XAttribute("ind1", " "), new XAttribute("ind2", " "),
                new XElement("subfield", new XAttribute("code", "a"), resume)));
        return r;
    }

    // ---------- Lecteur ISO 2709 ----------

    [Fact]
    public void ISO2709_genere_depuis_une_vraie_notice_relu_comme_le_MARCXML()
    {
        var xml = NoticeSudoc();
        var attendu = SudocClient.LireLivre(xml);
        var lecture = Iso2709.Lire(Iso2709.Ecrire(new[] { xml }), Sources.Moccam);

        Assert.Equal(1, lecture.NoticesLues);
        Assert.Equal(0, lecture.NoticesIgnorees);
        var l = Assert.Single(lecture.Livres);
        Assert.Equal(Sources.Moccam, l.Origine);
        Assert.Equal(attendu.Ean, l.Ean);
        Assert.Equal(attendu.Titre, l.Titre);
        Assert.Equal(attendu.Auteurs, l.Auteurs);
        Assert.Equal(attendu.Editeurs, l.Editeurs);
        Assert.Equal(attendu.Resume, l.Resume);
        Assert.Equal(attendu.PrixEuros, l.PrixEuros);
        Assert.StartsWith("La violence, le combat", l.Resume); // accents UTF-8 conservés
    }

    [Fact]
    public void ISO2709_plusieurs_notices_et_une_notice_abimee_ignoree()
    {
        var bonnes = Iso2709.Ecrire(new[] { Notice("9782000000019", "Premier"), Notice("9782000000026", "Deuxième") });
        var abimee = Encoding.ASCII.GetBytes("00099nam0 2299999   450 \u001E garbage\u001D");
        var fichier = bonnes.Concat(Encoding.ASCII.GetBytes("\r\n")).Concat(abimee).ToArray();

        var lecture = Iso2709.Lire(fichier, Sources.Moccam);
        Assert.Equal(3, lecture.NoticesLues);
        Assert.Equal(1, lecture.NoticesIgnorees);
        Assert.Equal(new[] { "Premier", "Deuxième" }, lecture.Livres.Select(l => l.Titre));
        Assert.Equal("9782000000019", lecture.Livres[0].Ean);
    }

    [Fact]
    public void ISO2709_en_ISO_8859_1_est_decode()
    {
        // Notice écrite en UTF-8 puis réencodée en Latin-1 octet par octet (répertoire recalculé).
        var xml = Notice("9782000000033", "Été à Noël");
        var utf8 = Iso2709.Ecrire(new[] { xml });
        var lecteur = Iso2709.VersMarcXml(utf8);
        Assert.Equal("Été à Noël", UnimarcTitre(lecteur));

        var latin1 = EcrireLatin1(xml);
        var l = Assert.Single(Iso2709.Lire(latin1, Sources.Moccam).Livres);
        Assert.Equal("Été à Noël", l.Titre);
    }

    [Fact]
    public void ISO5426_diacritiques_avant_la_lettre()
    {
        // « É » = 0xC2 'E' ; « à » = 0xC1 'a' ; « ç » = 0xD0 'c' ; « œ » = 0xFA
        var octets = new byte[] { 0xC2, (byte)'E', (byte)'t', 0xC2, (byte)'e', (byte)' ', 0xC1, (byte)'a', (byte)' ', (byte)'f', (byte)'a', 0xD0, (byte)'c', (byte)'o', (byte)'n', (byte)' ', (byte)'c', 0xFA, (byte)'u', (byte)'r' };
        Assert.Equal("Été à façon cœur", Iso2709.DecoderIso5426(octets));
    }

    private static string UnimarcTitre(XElement r) => BnfNouveautes.Core.Bnf.UnimarcParser.SousZones(r, "200", "a").First();

    private static byte[] EcrireLatin1(XElement record)
    {
        // Même structure que Iso2709.Ecrire, avec un encodage Latin-1.
        var latin = Encoding.Latin1;
        var corps = new MemoryStream();
        var rep = new StringBuilder();
        foreach (var champ in record.Elements().Where(e => e.Name.LocalName != "leader"))
        {
            var b = new List<byte>();
            if (champ.Name.LocalName == "controlfield") b.AddRange(latin.GetBytes(champ.Value));
            else
            {
                b.AddRange(Encoding.ASCII.GetBytes((string)champ.Attribute("ind1")! + (string)champ.Attribute("ind2")!));
                foreach (var sz in champ.Elements()) { b.Add(0x1F); b.AddRange(Encoding.ASCII.GetBytes((string)sz.Attribute("code")!)); b.AddRange(latin.GetBytes(sz.Value)); }
            }
            rep.Append((string)champ.Attribute("tag")!).Append((b.Count + 1).ToString("D4")).Append(corps.Length.ToString("D5"));
            corps.Write(b.ToArray()); corps.WriteByte(0x1E);
        }
        rep.Append('\u001E');
        int baseDonnees = 24 + rep.Length, longueur = baseDonnees + (int)corps.Length + 1;
        var o = new MemoryStream();
        o.Write(Encoding.ASCII.GetBytes($"{longueur:D5}nam0 22{baseDonnees:D5}   450 "));
        o.Write(Encoding.ASCII.GetBytes(rep.ToString()));
        o.Write(corps.ToArray());
        o.WriteByte(0x1D);
        return o.ToArray();
    }

    // ---------- Fusion de l'import avec le catalogue ----------

    [Fact]
    public void Import_complete_les_notices_BnF_et_ajoute_les_livres_absents()
    {
        var bnf = new List<Book>
        {
            new() { Ark = "ark:/1", Ean = "9782000000019", Titre = "Premier (BnF)", Resume = "" },
            new() { Ark = "ark:/2", Ean = "9782000000026", Titre = "Deuxième (BnF)", Resume = "Résumé BnF", PrixEuros = 10m },
        };
        var externes = new LivresExternes();
        var service = new ServiceEnrichissement(new(), null, null);
        var fichier = Iso2709.Ecrire(new[]
        {
            Notice("9782000000019", "Premier (Moccam)", resume: "Résumé Moccam", prix: "18,50 EUR"),
            Notice("9782000000026", "Deuxième (Moccam)", resume: "Autre résumé", prix: "12 EUR"),
            Notice("9782000000033", "Troisième, absent de la BnF"),
            Notice("9782000000033", "Troisième en double"),
            Notice("1234", "Sans ISBN valide"),
        });

        var bilan = ImportNotices.Importer(Iso2709.Lire(fichier, Sources.Moccam), bnf, externes, service, new DateTime(2026, 12, 11));

        Assert.Equal(5, bilan.Lues);
        Assert.Equal(1, bilan.Ajoutees);
        Assert.Equal(2, bilan.Completees);
        Assert.Equal(2, bilan.Ignorees); // doublon + ISBN invalide
        var ajoute = Assert.Single(externes.Importes);
        Assert.Equal("Troisième, absent de la BnF", ajoute.Titre);
        Assert.Equal(Sources.Moccam, ajoute.OrigineEffective);
        Assert.Equal(new DateTime(2026, 12, 11), ajoute.DateNotice);

        // La notice BnF n'est jamais modifiée : seuls les champs vides reçoivent la valeur Moccam.
        bnf[0].Complement = service.Obtenir("9782000000019");
        bnf[1].Complement = service.Obtenir("9782000000026");
        Assert.Equal("Premier (BnF)", bnf[0].Titre);
        Assert.Contains(bnf[0].Ajouts, a => a is { Champ: Champs.Resume, Valeur: "Résumé Moccam", Source: Sources.Moccam });
        Assert.Contains(bnf[0].Ajouts, a => a is { Champ: Champs.Prix, Source: Sources.Moccam });
        Assert.Equal(18.50m, bnf[0].Complement!.PrixComplementaire(bnf[0]));
        Assert.DoesNotContain(bnf[1].Ajouts, a => a.Champ is Champs.Resume or Champs.Prix);

        // Fusion : BnF d'abord, le livre importé ajouté, sans doublon.
        var fusion = FusionSources.Fusionner(bnf, externes.Tous);
        Assert.Equal(3, fusion.Count);

        // Un second import du même livre le met à jour au lieu de l'ajouter deux fois.
        var bilan2 = ImportNotices.Importer(Iso2709.Lire(Iso2709.Ecrire(new[] { Notice("9782000000033", "Troisième, corrigé") }), Sources.Moccam),
            bnf, externes, service, new DateTime(2026, 12, 12));
        Assert.Equal((0, 1), (bilan2.Ajoutees, bilan2.MisesAJour));
        Assert.Equal("Troisième, corrigé", Assert.Single(externes.Importes).Titre);
    }

    [Fact]
    public void Les_livres_importes_sont_enregistres_a_part()
    {
        var chemin = Path.Combine(Path.GetTempPath(), $"bnf-ext-{Guid.NewGuid():N}.json");
        try
        {
            var store = new StoreLivresExternes(chemin);
            var externes = new LivresExternes();
            externes.Importes.Add(new Book { Ean = "9782000000033", Titre = "Importé", Origine = Sources.Moccam });
            store.Enregistrer(externes);
            var relu = store.Charger();
            Assert.Equal(Sources.Moccam, Assert.Single(relu.Importes).Origine);
        }
        finally { File.Delete(chemin); }
    }

    // ---------- Web service Moccam (réponses construites : aucune connexion réelle) ----------

    [Fact]
    public void Moccam_les_identifiants_sont_masques_dans_les_URL()
    {
        var c = new MoccamClient("libraire", "s3cr3t&x", "http://moccam-en-ligne.fr/rechercher");
        var url = c.Url("exporter_ean.php", ("EAN", "9782000000019"));
        Assert.Contains("field_pwd_mel_utilisateur=s3cr3t%26x", url.ToString());
        var masquee = MoccamClient.Masquer(url);
        Assert.DoesNotContain("s3cr3t", masquee);
        Assert.DoesNotContain("libraire", masquee);
        Assert.Contains("EAN=9782000000019", masquee);
        Assert.True(c.EnClair);
        Assert.False(new MoccamClient("a", "b").EnClair); // https par défaut
    }

    [Fact]
    public void Moccam_liste_des_paniers_quelle_que_soit_la_casse_des_cles()
    {
        var paniers = MoccamClient.LirePaniers("""
            [{"ID_panier":"123","date_creation":"2026-12-01","Description":"Rentrée","nb_notices":"42"},
             {"id_panier":456,"Date_Creation":"2026-12-05","description":"Noël","NB_NOTICES":3}]
            """);
        Assert.Equal(2, paniers.Count);
        Assert.Equal(("123", "Rentrée", 42), (paniers[0].Id, paniers[0].Description, paniers[0].NombreNotices));
        Assert.Equal(("456", "Noël", 3), (paniers[1].Id, paniers[1].Description, paniers[1].NombreNotices));
        Assert.Equal("Noël (3 notice(s)) · 2026-12-05", paniers[1].Affichage);
        Assert.Empty(MoccamClient.LirePaniers("[]"));
        Assert.Single(MoccamClient.LirePaniers("""{"paniers":[{"ID_PANIER":"9","description":"x"}]}"""));
    }

    [Fact]
    public void Moccam_liens_d_export_d_un_panier()
    {
        var liens = MoccamClient.LiensExport("""{"fichiers":["https://moccam-en-ligne.fr/export/p123_1.iso","export/p123_2.iso"],"nb":2}""",
            new Uri("https://moccam-en-ligne.fr/rechercher/"));
        Assert.Equal(new[] { "https://moccam-en-ligne.fr/export/p123_1.iso", "https://moccam-en-ligne.fr/rechercher/export/p123_2.iso" },
            liens.Select(u => u.ToString()));
    }

    [Fact]
    public void Moccam_export_de_panier_ignore_les_notices_d_autorite()
    {
        // Réponse donnée en exemple dans la documentation mel_api.pdf (section IV).
        var liens = MoccamClient.LiensExport(
            """{"nb_notices":2,"autorites":{"Notices autorites":"http:\/\/moccam-en-ligne.fr\/download\/export4247729.pan"},"biblio":"http:\/\/moccam-en-ligne.fr\/download\/export4247728.pan"}""",
            new Uri("https://moccam-en-ligne.fr/rechercher/"));
        Assert.Equal(new[] { "http://moccam-en-ligne.fr/download/export4247728.pan" }, liens.Select(u => u.ToString()));
    }

    [Fact]
    public void Moccam_reconnait_le_filtre_anti_robots()
    {
        Assert.True(MoccamClient.EstBlocageAntiRobots(System.Net.HttpStatusCode.Forbidden, new[] { "challenge" }));
        Assert.False(MoccamClient.EstBlocageAntiRobots(System.Net.HttpStatusCode.Forbidden, Array.Empty<string>())); // vrai refus du service
        Assert.False(MoccamClient.EstBlocageAntiRobots(System.Net.HttpStatusCode.OK, new[] { "challenge" }));
        Assert.Contains("moccam@free.fr", new MoccamBloqueException().Message);
    }

    /// <summary>Réponse du site constatée le 11/12/2026 : HTTP 403, « cf-mitigated: challenge », page de vérification.</summary>
    private sealed class FauxCloudflare : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var r = new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden) { Content = new StringContent("<html>Just a moment...</html>") };
            r.Headers.Add("cf-mitigated", "challenge");
            return Task.FromResult(r);
        }
    }

    [Fact]
    public async Task Moccam_bloque_par_le_filtre_donne_un_message_clair()
    {
        var c = new MoccamClient("libraire", "secret", http: new HttpClient(new FauxCloudflare())) { Limiteur = new Limiteur("Test", 1000) };
        var ex = await Assert.ThrowsAsync<MoccamBloqueException>(() => c.ListerPaniersAsync());
        Assert.Contains("anti-robots", ex.Message);
        Assert.DoesNotContain("secret", ex.Message);
    }

    [Fact]
    public void Moccam_detection_des_reponses()
    {
        Assert.True(MoccamClient.EstIso2709(Iso2709.Ecrire(new[] { Notice("9782000000019", "x") })));
        Assert.False(MoccamClient.EstIso2709(Encoding.UTF8.GetBytes("<html>Erreur</html>")));
        Assert.True(MoccamClient.RefusDansTexte("<html>Identifiant ou mot de passe incorrect</html>"));
        Assert.False(MoccamClient.RefusDansTexte("""[{"ID_panier":"1"}]"""));
    }

    // ---------- Coffre des identifiants (Gestionnaire d'identifiants Windows) ----------

    [Fact]
    public void Identifiant_masque_le_secret()
    {
        Assert.Equal("", CoffreIdentifiants.Masquer(""));
        Assert.Equal("••••••••", CoffreIdentifiants.Masquer("court"));
        Assert.Equal("••••••••WXYZ", CoffreIdentifiants.Masquer("AIzaSyA-0123456789WXYZ"));
        var id = new Identifiant("libraire", "motdepasse-tres-long");
        Assert.DoesNotContain("motdepasse", id.ToString());
        Assert.Contains("libraire", id.ToString());
    }

    [Fact]
    public void Coffre_ecrit_relit_et_efface_un_identifiant_de_test()
    {
        if (!OperatingSystem.IsWindows()) return;
        const string cible = "Iphigenie:Test";
        try
        {
            CoffreIdentifiants.Ecrire(cible, "utilisateur-test", "secret de test é€");
            var lu = CoffreIdentifiants.Lire(cible);
            Assert.NotNull(lu);
            Assert.Equal("utilisateur-test", lu!.Utilisateur);
            Assert.Equal("secret de test é€", lu.Secret);
            CoffreIdentifiants.Ecrire(cible, "utilisateur-test", "nouveau"); // remplacement
            Assert.Equal("nouveau", CoffreIdentifiants.Lire(cible)!.Secret);
        }
        finally
        {
            CoffreIdentifiants.Effacer(cible);
        }
        Assert.Null(CoffreIdentifiants.Lire(cible));
        Assert.False(CoffreIdentifiants.Effacer(cible));
    }
}

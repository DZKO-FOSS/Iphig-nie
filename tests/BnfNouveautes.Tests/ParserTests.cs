// SPDX-License-Identifier: AGPL-3.0-or-later
using BnfNouveautes.Core.Bnf;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Search;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.Tests;

public class ParserTests
{
    private static SruPage Sample() =>
        UnimarcParser.ParseResponse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "sru-sample.xml")));

    [Fact]
    public void Lit_le_total_et_la_position_suivante()
    {
        var page = Sample();
        Assert.Equal(231, page.NombreTotal);
        Assert.Equal(43, page.PositionSuivante);
        Assert.Equal(3, page.Livres.Count);
    }

    [Fact]
    public void Extrait_les_champs_principaux()
    {
        var b = Sample().Livres[0];
        Assert.Equal("ark:/12148/cb48857014c", b.Ark);
        Assert.Equal("La Rochelle", b.Titre);
        Assert.Equal("l'indomptable", b.ComplementTitre);
        Assert.Equal(new[] { "Jean-Yves Selo" }, b.Auteurs);
        Assert.Equal(new[] { "Anne Martin (traducteur)" }, b.Contributeurs);
        Assert.Equal(new[] { "La geste" }, b.Editeurs);
        Assert.Equal(2026, b.AnneePublication);
        Assert.Equal("979-10-353-3429-1", b.Isbn);
        Assert.Equal("9791035334291", b.Ean);
        Assert.Equal(20m, b.PrixEuros);
        Assert.Equal("944", b.CodeGenre);
        Assert.Equal("Histoire de la France (depuis 486)", b.Genre);
        Assert.Equal("Monuments -- La Rochelle", Assert.Single(b.Sujets));
        Assert.True(b.ACouverture);
        Assert.Equal(new DateTime(2026, 10, 22), b.DateNotice);
        Assert.Contains("couverture?appName=NE&idArk=ark:/12148/cb48857014c", b.UrlCouverture);
    }

    [Fact]
    public void Lit_le_public_vise_en_zone_100()
    {
        Assert.All(Sample().Livres, b => Assert.Equal("m", b.CodePublic));
        Assert.All(Sample().Livres, b => Assert.False(b.EstJeunesse));

        const string ns = "info:lc/xmlns/marcxchange-v2";
        var marc = System.Xml.Linq.XElement.Parse(
            $"<record xmlns=\"{ns}\" id=\"ark:/12148/cbX\"><datafield tag=\"100\" ind1=\" \" ind2=\" \">" +
            "<subfield code=\"a\">20261116d2026    a  y0frey50      ba</subfield></datafield></record>");
        var jeunesse = UnimarcParser.ParseRecord(marc);
        Assert.Equal("a", jeunesse.CodePublic);
        Assert.True(jeunesse.EstJeunesse);
        Assert.Equal(FamillesGenre.Jeunesse, jeunesse.FamilleGenre);
    }

    [Fact]
    public void Retire_les_caracteres_de_non_tri_et_lit_la_collection_410()
    {
        var b = Sample().Livres[1];
        Assert.Equal("Le Petit futé", b.Collection);
        Assert.Equal(15.95m, b.PrixEuros);
        Assert.Equal("Guides touristiques et de visite", Assert.Single(b.FormesRameau));
        Assert.Empty(b.Auteurs);
        Assert.False(b.ACouverture);
    }

    [Fact]
    public void Autoedition_214_sans_le_code_BNFAE()
    {
        var b = Sample().Livres[2];
        Assert.Equal(new[] { "Jean-Christophe Vergne" }, b.Editeurs);
        Assert.Equal("1944 ; 6", b.Collection);
        Assert.Equal("AE", b.CodeGenre);
        Assert.Equal(new[] { "Jean-Christophe Vergne" }, b.Auteurs);
    }

    [Theory]
    [InlineData("8,50 EUR", 8.50)]
    [InlineData("16 EUR", 16)]
    [InlineData("1 250,00 EUR", 1250)]
    [InlineData("12 €", 12)]
    public void Prix_en_euros(string brut, double attendu) =>
        Assert.Equal((decimal)attendu, UnimarcParser.ParsePrixEuros(brut));

    [Theory]
    [InlineData("25 CHF")]
    [InlineData("")]
    [InlineData("Gratuit")]
    public void Prix_non_euros(string brut) => Assert.Null(UnimarcParser.ParsePrixEuros(brut));

    [Fact]
    public void Erreur_SRU_levee_en_exception()
    {
        var xml = "<srw:searchRetrieveResponse xmlns:srw=\"http://www.loc.gov/zing/srw/\" xmlns:sd=\"http://www.loc.gov/zing/srw/diagnostic/\"><srw:numberOfRecords>0</srw:numberOfRecords><srw:diagnostics><sd:diagnostic><sd:uri>x</sd:uri><sd:message>Séquence de tri non supportée</sd:message></sd:diagnostic></srw:diagnostics></srw:searchRetrieveResponse>";
        var ex = Assert.Throws<BnfApiException>(() => UnimarcParser.ParseResponse(xml));
        Assert.Contains("tri non supportée", ex.Message);
    }

    [Fact]
    public void Une_notice_en_erreur_est_ignoree_sans_faire_echouer_la_page()
    {
        // Cas réel (BnF, notices du 03 au 16/04/2026, position 590) : diagnostic à l'intérieur d'une notice.
        var xml = "<srw:searchRetrieveResponse xmlns:srw=\"http://www.loc.gov/zing/srw/\"><srw:numberOfRecords>769</srw:numberOfRecords>" +
                  "<srw:records><srw:record><srw:recordSchema>marcxchange</srw:recordSchema><srw:recordData>" +
                  "<srw:diagnostics><sd:diagnostic xmlns:sd=\"http://www.loc.gov/zing/srw/diagnostic/\"><sd:uri>info:srw/diagnostic/1/131</sd:uri>" +
                  "<sd:message>erreur de traitement</sd:message></sd:diagnostic></srw:diagnostics></srw:recordData>" +
                  "<srw:recordIdentifier>ark:/12148/cb48750433w</srw:recordIdentifier></srw:record></srw:records>" +
                  "<srw:nextRecordPosition>701</srw:nextRecordPosition></srw:searchRetrieveResponse>";
        var page = UnimarcParser.ParseResponse(xml);
        Assert.Empty(page.Livres);
        Assert.Equal(769, page.NombreTotal);
        Assert.Equal(701, page.PositionSuivante);
    }

    [Fact]
    public void Requete_et_url()
    {
        var q = BnfSruClient.RequeteNouveautes(new DateTime(2026, 11, 1), new DateTime(2026, 11, 15));
        Assert.Equal("bib.FrenchNationalBibliography all \"Books\" and bib.creationdate >= \"20261101\" and bib.creationdate < \"20261115\"", q);
        var url = BnfSruClient.ConstruireUrl(q, 201, 200);
        Assert.StartsWith("https://catalogue.bnf.fr/api/SRU?version=1.2&operation=searchRetrieve&recordSchema=unimarcXchange&maximumRecords=200&startRecord=201&query=bib.FrenchNationalBibliography%20all%20%22Books%22", url);
    }
}

public class RechercheTests
{
    private static readonly List<Book> Livres = UnimarcParser.ParseResponse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "sru-sample.xml"))).Livres.ToList();

    [Fact]
    public void Recherche_libre_sans_accents_ni_casse()
    {
        var r = new RechercheLivres(Livres);
        Assert.Single(r.Filtrer(new CriteresRecherche(TexteLibre: "ROCHELLE indomptable")));
        Assert.Single(r.Filtrer(new CriteresRecherche(TexteLibre: "editions universite", AfficherGuides: true)));
        Assert.Single(r.Filtrer(new CriteresRecherche(TexteLibre: "petit fute", AfficherGuides: true)));
    }

    [Fact]
    public void Recherche_ISBN_avec_ou_sans_tirets()
    {
        var r = new RechercheLivres(Livres);
        Assert.Single(r.Filtrer(new CriteresRecherche(TexteLibre: "979-10-353-3429-1")));
        Assert.Single(r.Filtrer(new CriteresRecherche(TexteLibre: "9791035334291")));
    }

    [Fact]
    public void Filtres_par_colonne_cumulatifs()
    {
        var r = new RechercheLivres(Livres);
        Assert.Single(r.Filtrer(new CriteresRecherche(Auteur: "selo")));
        Assert.Single(r.Filtrer(new CriteresRecherche(Auteur: "martin"))); // traducteur
        Assert.Single(r.Filtrer(new CriteresRecherche(Editeur: "geste")));
        Assert.Single(r.Filtrer(new CriteresRecherche(CodeGenre: "910", AfficherGuides: true)));
        Assert.Empty(r.Filtrer(new CriteresRecherche(Titre: "rochelle", CodeGenre: "910", AfficherGuides: true)));
        Assert.Equal(3, r.Filtrer(new CriteresRecherche(AfficherGuides: true)).Count());
    }

    [Fact]
    public void Guides_touristiques_masques_par_defaut()
    {
        var r = new RechercheLivres(Livres);
        Assert.True(Livres[1].EstGuideTouristique);
        Assert.Empty(r.Filtrer(new CriteresRecherche(TexteLibre: "petit fute")));
        Assert.Equal(2, r.Filtrer(new CriteresRecherche()).Count());
    }

    [Fact]
    public void Langues_etrangeres_masquees_par_defaut()
    {
        var anglais = new Book { Titre = "Justice according to law", Langue = "eng" };
        var bilingue = new Book { Titre = "Poèmes", Langue = "fre, eng" };
        var inconnue = new Book { Titre = "Sans langue" };
        Assert.False(anglais.EstEnFrancais);
        Assert.True(bilingue.EstEnFrancais);
        Assert.True(inconnue.EstEnFrancais);

        var r = new RechercheLivres(new[] { anglais, bilingue, inconnue });
        Assert.Equal(2, r.Filtrer(new CriteresRecherche()).Count());
        Assert.Equal(3, r.Filtrer(new CriteresRecherche(AfficherLanguesEtrangeres: true)).Count());
    }

    [Fact]
    public void Selection_garde_N_livres_visibles_et_les_masques_intercales()
    {
        var livres = new List<Book>
        {
            new() { Titre = "A", Langue = "fre" },
            new() { Titre = "Guide", Langue = "fre", FormesRameau = { "Guides touristiques et de visite" } },
            new() { Titre = "B", Langue = "fre" },
            new() { Titre = "English", Langue = "eng" },
            new() { Titre = "C", Langue = "fre" },
        };
        var sel = CatalogueUpdater.Selectionner(livres, 2, l => l.VisibleParDefaut);
        Assert.Equal(new[] { "A", "Guide", "B" }, sel.Select(l => l.Titre));
    }

    [Fact]
    public void Tri_du_plus_recent_au_plus_ancien()
    {
        var tries = CatalogueUpdater.Trier(Livres).Select(l => l.Titre).ToList();
        Assert.Equal(new[] { "Point final", "La Rochelle", "Maurice, Rodrigues" }, tries);
    }

    [Fact]
    public async Task Stockage_json_aller_retour()
    {
        var chemin = Path.Combine(Path.GetTempPath(), $"bnf-test-{Guid.NewGuid():N}", "catalogue.json");
        var store = new CatalogueStore(chemin);
        await store.EnregistrerAsync(new CatalogueLocal { DerniereMiseAJour = new DateTime(2026, 12, 10), Livres = Livres });
        var relu = await store.ChargerAsync();
        Assert.NotNull(relu);
        Assert.Equal(3, relu!.Livres.Count);
        Assert.Equal("La Rochelle", relu.Livres[0].Titre);
        Assert.Contains("Histoire de la France", File.ReadAllText(chemin)); // accents non échappés
        Directory.Delete(Path.GetDirectoryName(chemin)!, true);
    }
}

// SPDX-License-Identifier: AGPL-3.0-or-later
using BnfNouveautes.Core.Bnf;
using BnfNouveautes.Core.Commandes;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Search;
using BnfNouveautes.Core.Storage;

namespace BnfNouveautes.Tests;

public class FamillesGenreTests
{
    [Fact]
    public void Chaque_rubrique_sauf_AE_appartient_a_un_des_12_genres()
    {
        foreach (var code in CadreClassement.Libelles.Keys.Where(c => c != "AE"))
            Assert.Contains(FamillesGenre.Famille(code), FamillesGenre.Liste);
    }

    [Fact]
    public void Exactement_12_genres_distincts_tous_utilises()
    {
        Assert.Equal(12, FamillesGenre.Liste.Distinct().Count());
        var utilises = CadreClassement.Libelles.Keys.Where(c => c != "AE").Select(c => FamillesGenre.Famille(c)).Distinct();
        Assert.Equal(FamillesGenre.Liste.OrderBy(x => x), utilises.OrderBy(x => x));
        Assert.DoesNotContain(FamillesGenre.NonClasse, FamillesGenre.Liste);
    }

    [Theory]
    [InlineData("AE")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("123")]
    public void AE_vide_ou_inconnu_non_classe(string? code) =>
        Assert.Equal(FamillesGenre.NonClasse, FamillesGenre.Famille(code));

    [Theory]
    [InlineData("803", FamillesGenre.RomansFiction)]
    [InlineData("840", FamillesGenre.RomansFiction)]
    [InlineData("805", FamillesGenre.BandeDessinee)]
    [InlineData("809", FamillesGenre.Jeunesse)]
    [InlineData("920", FamillesGenre.Biographies)]
    [InlineData("910", FamillesGenre.Voyages)]
    [InlineData("004", FamillesGenre.Sciences)]
    [InlineData("650", FamillesGenre.Societe)]
    [InlineData("796", FamillesGenre.ViePratique)]
    public void Exemples_de_correspondance(string code, string famille) =>
        Assert.Equal(famille, FamillesGenre.Famille(code));

    [Fact]
    public void Ouvrages_pour_la_jeunesse_l_emporte_sur_le_code()
    {
        var livre = new Book { CodeGenre = "560", FormesRameau = { "Ouvrages pour la jeunesse" } };
        Assert.True(livre.EstJeunesse);
        Assert.Equal(FamillesGenre.Jeunesse, livre.FamilleGenre);
        Assert.Equal(FamillesGenre.Sciences, new Book { CodeGenre = "560" }.FamilleGenre);
        Assert.Equal(FamillesGenre.Jeunesse, FamillesGenre.Famille("560", new[] { "Ouvrages pour la jeunesse" }));
    }

    [Theory]
    [InlineData("a", "593", true)]
    [InlineData("b", "", true)]
    [InlineData("j", "AE", true)]
    [InlineData("m", "809", true)]   // rubrique Littérature pour la jeunesse
    [InlineData("m", "803", false)]
    [InlineData("k", "520", false)]
    [InlineData("", "803", false)]   // ancien catalogue sans public visé
    public void Regles_jeunesse(string codePublic, string codeGenre, bool attendu)
    {
        var livre = new Book { CodePublic = codePublic, CodeGenre = codeGenre };
        Assert.Equal(attendu, livre.EstJeunesse);
        Assert.Equal(attendu ? "Jeunesse" : "Adulte", livre.PublicAffichage);
        if (attendu) Assert.Equal(FamillesGenre.Jeunesse, livre.FamilleGenre);
    }

    private static List<Book> Echantillon() => new()
    {
        new() { Titre = "Roman", Langue = "fre", CodeGenre = "803", CodePublic = "m" },
        new() { Titre = "Poésie", Langue = "fre", CodeGenre = "801", CodePublic = "m" },
        new() { Titre = "Dinosaures", Langue = "fre", CodeGenre = "560", CodePublic = "a" },
        new() { Titre = "Album", Langue = "fre", CodeGenre = "809" },
        new() { Titre = "Autoédité", Langue = "fre", CodeGenre = "AE" },
    };

    [Fact]
    public void Filtre_par_genre_simplifie_ou_par_code_BnF()
    {
        var r = new RechercheLivres(Echantillon());
        Assert.Equal(new[] { "Dinosaures", "Album" },
            r.Filtrer(new CriteresRecherche(CodeGenre: FamillesGenre.Jeunesse, Classification12Genres: true)).Select(l => l.Titre));
        Assert.Equal("Roman", Assert.Single(r.Filtrer(new CriteresRecherche(CodeGenre: FamillesGenre.RomansFiction, Classification12Genres: true))).Titre);
        Assert.Equal("Autoédité", Assert.Single(r.Filtrer(new CriteresRecherche(CodeGenre: FamillesGenre.NonClasse, Classification12Genres: true))).Titre);
        // Sans la case : le filtre porte sur le code BnF.
        Assert.Equal("Dinosaures", Assert.Single(r.Filtrer(new CriteresRecherche(CodeGenre: "560"))).Titre);
        Assert.Empty(r.Filtrer(new CriteresRecherche(CodeGenre: FamillesGenre.Jeunesse)));
    }

    [Fact]
    public void Filtre_par_public()
    {
        var r = new RechercheLivres(Echantillon());
        Assert.Equal(new[] { "Dinosaures", "Album" }, r.Filtrer(new CriteresRecherche(Public: PublicCible.Jeunesse)).Select(l => l.Titre));
        Assert.Equal(new[] { "Roman", "Poésie", "Autoédité" }, r.Filtrer(new CriteresRecherche(Public: PublicCible.Adulte)).Select(l => l.Titre));
        Assert.Equal(5, r.Filtrer(new CriteresRecherche()).Count());
        Assert.Single(r.Filtrer(new CriteresRecherche(Public: PublicCible.Jeunesse, CodeGenre: "809")));
    }

    [Fact]
    public void Export_csv_genre_et_public_selon_la_classification()
    {
        var panier = new Panier();
        panier.Ajouter(new Book { Ark = "ark:/1", Titre = "Dinosaures", CodeGenre = "560", Genre = "Paléontologie", CodePublic = "a" });

        var bnf = PanierExport.VersCsv(panier, new DateTime(2026, 12, 10)).Split("\r\n");
        Assert.Contains(";Collection;Genre;Public;Année;", bnf[0]);
        Assert.Contains(";560 – Paléontologie;Jeunesse;", bnf[1]);

        var douze = PanierExport.VersCsv(panier, new DateTime(2026, 12, 10), classification12Genres: true).Split("\r\n");
        Assert.Contains(";Jeunesse;Jeunesse;", douze[1]);
    }

    [Fact]
    public void Proprietes_calculees_absentes_du_json_et_ancien_json_lisible()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new Book { CodeGenre = "803", CodePublic = "m" });
        Assert.DoesNotContain("FamilleGenre", json);
        Assert.DoesNotContain("EstJeunesse", json);
        Assert.Contains("\"CodePublic\":\"m\"", json);

        var ancien = System.Text.Json.JsonSerializer.Deserialize<Book>("{\"Titre\":\"X\",\"CodeGenre\":\"809\"}")!;
        Assert.Equal("", ancien.CodePublic);
        Assert.True(ancien.EstJeunesse);
    }

    [Fact]
    public void Preferences_aller_retour_et_defaut()
    {
        var chemin = Path.Combine(Path.GetTempPath(), $"bnf-pref-{Guid.NewGuid():N}.json");
        try
        {
            var store = new PreferencesStore(chemin);
            Assert.False(store.Charger().Classification12Genres);
            store.Enregistrer(new Preferences { Classification12Genres = true });
            Assert.True(store.Charger().Classification12Genres);
            File.WriteAllText(chemin, "pas du json");
            Assert.False(store.Charger().Classification12Genres);
        }
        finally
        {
            File.Delete(chemin);
        }
    }
}

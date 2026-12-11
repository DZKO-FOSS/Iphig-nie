// SPDX-License-Identifier: AGPL-3.0-or-later
using BnfNouveautes.Core.Commandes;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Tests;

public class PanierTests
{
    private static Book Livre(string ark, decimal? prix, string titre = "Titre") =>
        new() { Ark = ark, Titre = titre, PrixEuros = prix };

    [Fact]
    public void Prix_HT_a_partir_du_prix_public_TTC()
    {
        Assert.Equal(8.44m, Tarifs.Ht(8.90m));   // 8,90 / 1,055 = 8,436…
        Assert.Equal(18.96m, Tarifs.Ht(20.00m)); // 18,957…
        Assert.Equal(0m, Tarifs.Ht(0m));
    }

    [Fact]
    public void Ajouter_deux_fois_augmente_la_quantite()
    {
        var panier = new Panier();
        var livre = Livre("ark:/1", 10m);
        var (l1, nouvelle1) = panier.Ajouter(livre);
        // Même livre rechargé depuis le catalogue (autre instance, même ARK).
        var (l2, nouvelle2) = panier.Ajouter(Livre("ark:/1", 10m));
        Assert.True(nouvelle1);
        Assert.False(nouvelle2);
        Assert.Same(l1, l2);
        Assert.Single(panier.Lignes);
        Assert.Equal(2, l1.Quantite);
        Assert.Equal(2, panier.NombreExemplaires);
    }

    [Fact]
    public void Totaux_avec_et_sans_remise_bibliotheques()
    {
        var panier = new Panier();
        panier.Ajouter(Livre("ark:/1", 21.10m));   // HT 20,00
        panier.Ajouter(Livre("ark:/2", 10.55m), 3); // HT 10,00 × 3
        panier.Ajouter(Livre("ark:/3", null));      // sans prix : ignoré

        Assert.Equal(50.00m, panier.TotalHt);
        Assert.Equal(2.75m, panier.Tva);
        Assert.Equal(52.75m, panier.TotalTtc);
        Assert.Equal(1, panier.NombreSansPrix);

        int modifs = 0;
        panier.Modifie += (_, _) => modifs++;
        panier.RemiseBibliotheques = true;
        Assert.Equal(50.00m, panier.TotalHtBrut);
        Assert.Equal(4.50m, panier.MontantRemise);
        Assert.Equal(45.50m, panier.TotalHt);
        Assert.Equal(2.50m, panier.Tva);
        Assert.Equal(48.00m, panier.TotalTtc);
        Assert.Equal(27.30m, panier.Lignes[1].TotalHt);
        Assert.True(modifs > 0);

        // Une ligne ajoutée après coup reçoit aussi la remise.
        var (l, _) = panier.Ajouter(Livre("ark:/4", 10.55m));
        Assert.Equal(9.10m, l.TotalHt);
    }

    [Fact]
    public void Quantite_bornee_et_retrait()
    {
        var panier = new Panier();
        var (l, _) = panier.Ajouter(Livre("ark:/1", 10m));
        l.Quantite = 0;
        Assert.Equal(1, l.Quantite);
        panier.Retirer(l);
        Assert.Empty(panier.Lignes);
        Assert.Equal(0m, panier.TotalTtc);
    }

    [Fact]
    public void Export_csv_pour_Excel()
    {
        var panier = new Panier { RemiseBibliotheques = true };
        var livre = Livre("ark:/1", 21.10m, "Un titre; avec \"guillemets\"");
        livre.Auteurs.Add("=Formule");
        panier.Ajouter(livre, 2);

        var csv = PanierExport.VersCsv(panier, new DateTime(2026, 12, 10, 9, 30, 0));
        var lignes = csv.Split("\r\n");
        Assert.StartsWith("EAN;ISBN;Titre;Auteur(s);Éditeur", lignes[0]);
        Assert.Contains("\"Un titre; avec \"\"guillemets\"\"\"", lignes[1]);
        Assert.Contains(";'=Formule;", lignes[1]);
        Assert.EndsWith(";Total HT;Source;Bibliothèques Sudoc", lignes[0]);
        Assert.EndsWith(";2;21,10;20,00;9 %;36,40;BnF;", lignes[1]); // source BnF, bibliothèques Sudoc pas encore connues
        Assert.Contains("Remise bibliothèques 9 %;-3,60", csv);
        Assert.Contains("Total HT;36,40", csv);
        Assert.Contains("Total TTC;38,40", csv);
        Assert.Contains("Panier du;10/12/2026 09:30", csv);
    }

    [Fact]
    public void Enregistrement_et_rechargement()
    {
        var chemin = Path.Combine(Path.GetTempPath(), $"bnf-panier-{Guid.NewGuid():N}.json");
        try
        {
            var store = new PanierStore(chemin);
            Assert.Null(store.Charger());

            var panier = new Panier { RemiseBibliotheques = true };
            panier.Ajouter(Livre("ark:/1", 12.50m, "Été"), 3);
            store.Enregistrer(panier.VersEnregistrement());

            var relu = new Panier();
            relu.Charger(store.Charger()!);
            Assert.True(relu.RemiseBibliotheques);
            Assert.Single(relu.Lignes);
            Assert.Equal("Été", relu.Lignes[0].Livre.Titre);
            Assert.Equal(3, relu.Lignes[0].Quantite);
            Assert.Equal(panier.TotalTtc, relu.TotalTtc);
        }
        finally
        {
            File.Delete(chemin);
        }
    }
}

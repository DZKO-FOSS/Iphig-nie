// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using BnfNouveautes.Core.Commandes;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Tests;

public class PaniersTests
{
    private static Book Livre(string ark, decimal prix) => new() { Ark = ark, Titre = ark, PrixEuros = prix };

    [Fact]
    public void Toujours_au_moins_un_panier_et_noms_libres()
    {
        var paniers = new Paniers(new Random(1));
        Assert.Single(paniers.Liste);
        Assert.Equal("Panier 1", paniers.Premier.Nom);
        Assert.Equal("Panier 2", paniers.Creer()!.Nom);
        Assert.Equal("Panier 3", paniers.Creer()!.Nom);
        paniers.Renommer(paniers.Liste[1], "Commande jeunesse");
        Assert.Equal("Panier 2", paniers.Creer()!.Nom); // premier numéro libre
        Assert.Equal("Mon panier", paniers.Creer("Mon panier")!.Nom);
    }

    [Fact]
    public void Renommer_vide_garde_l_ancien_nom()
    {
        var paniers = new Paniers(new Random(1));
        var p = paniers.Premier;
        paniers.Renommer(p, "  Médiathèque  ");
        Assert.Equal("Médiathèque", p.Nom);
        paniers.Renommer(p, "   ");
        Assert.Equal("Médiathèque", p.Nom);
        paniers.Renommer(p, null);
        Assert.Equal("Médiathèque", p.Nom);
    }

    [Fact]
    public void Supprimer_refuse_le_dernier_panier()
    {
        var paniers = new Paniers(new Random(1));
        Assert.False(paniers.PeutSupprimer);
        Assert.False(paniers.Supprimer(paniers.Premier));
        Assert.Single(paniers.Liste);

        var deuxieme = paniers.Creer()!;
        Assert.True(paniers.Supprimer(paniers.Premier));
        Assert.Same(deuxieme, Assert.Single(paniers.Liste));
    }

    [Fact]
    public void Reorganiser_change_le_premier_panier()
    {
        var paniers = new Paniers(new Random(1));
        var a = paniers.Premier;
        var b = paniers.Creer()!;
        var c = paniers.Creer()!;

        paniers.Deplacer(c, 0);
        Assert.Equal(new[] { c, a, b }, paniers.Liste);
        Assert.Same(c, paniers.Premier);

        paniers.DeplacerADroite(c);
        Assert.Equal(new[] { a, c, b }, paniers.Liste);
        paniers.DeplacerAGauche(a); // déjà en premier : rien ne change
        Assert.Equal(new[] { a, c, b }, paniers.Liste);
        paniers.Deplacer(a, 99);   // borné à la fin
        Assert.Equal(new[] { c, b, a }, paniers.Liste);

        // Le « double-clic » ajoute au premier panier.
        paniers.Premier.Ajouter(Livre("ark:/1", 10m));
        Assert.Single(c.Lignes);
        Assert.Empty(a.Lignes);
    }

    [Fact]
    public void Modifie_leve_pour_les_paniers_et_la_liste()
    {
        var paniers = new Paniers(new Random(1));
        int n = 0;
        paniers.Modifie += (_, _) => n++;
        var b = paniers.Creer()!;                         // ajout
        Assert.True(n > 0); n = 0;
        b.Ajouter(Livre("ark:/1", 10m));                 // contenu
        Assert.True(n > 0); n = 0;
        paniers.Renommer(b, "B");                        // nom
        Assert.True(n > 0); n = 0;
        paniers.ChangerCouleur(b);                       // couleur
        Assert.True(n > 0); n = 0;
        paniers.Deplacer(b, 0);                          // ordre
        Assert.True(n > 0); n = 0;
        paniers.Supprimer(b);                            // suppression
        Assert.True(n > 0); n = 0;
        b.Ajouter(Livre("ark:/2", 10m));                 // panier supprimé : plus suivi
        Assert.Equal(0, n);
    }

    [Fact]
    public void Enregistrement_aller_retour_dans_l_ordre()
    {
        var dossier = Path.Combine(Path.GetTempPath(), $"bnf-paniers-{Guid.NewGuid():N}");
        try
        {
            var store = new PaniersStore(Path.Combine(dossier, "paniers.json"));
            Assert.Null(store.Charger());

            var paniers = new Paniers(new Random(2));
            var a = paniers.Premier;
            var b = paniers.Creer("Jeunesse")!;
            b.RemiseBibliotheques = true;
            b.Ajouter(Livre("ark:/1", 12.50m), 3);
            a.Ajouter(Livre("ark:/2", 8m));
            paniers.Deplacer(b, 0);
            store.Enregistrer(paniers.VersEnregistrement());

            var relu = new Paniers(new Random(3));
            relu.Charger(store.Charger()!);
            Assert.Equal(new[] { "Jeunesse", "Panier 1" }, relu.Liste.Select(p => p.Nom));
            Assert.Equal(new[] { b.Id, a.Id }, relu.Liste.Select(p => p.Id));
            Assert.Equal(new[] { b.Couleur, a.Couleur }, relu.Liste.Select(p => p.Couleur));
            Assert.True(relu.Premier.RemiseBibliotheques);
            Assert.Equal(3, relu.Premier.Lignes[0].Quantite);
            Assert.Equal(b.TotalTtc, relu.Premier.TotalTtc);
            Assert.False(relu.Liste[1].RemiseBibliotheques);
        }
        finally
        {
            if (Directory.Exists(dossier)) Directory.Delete(dossier, true);
        }
    }

    [Fact]
    public void Migration_de_l_ancien_panier_json()
    {
        var dossier = Path.Combine(Path.GetTempPath(), $"bnf-paniers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dossier);
        try
        {
            // Ancien format : un seul panier, sans nom ni couleur.
            var ancien = new PanierStore(Path.Combine(dossier, "panier.json"));
            var p = new Panier { RemiseBibliotheques = true };
            p.Ajouter(Livre("ark:/1", 20m), 2);
            var enregistre = p.VersEnregistrement();
            enregistre.Nom = ""; enregistre.Couleur = ""; enregistre.Id = "";
            File.WriteAllText(ancien.Chemin, JsonSerializer.Serialize(enregistre));
            var contenuAncien = File.ReadAllText(ancien.Chemin);

            var store = new PaniersStore(Path.Combine(dossier, "paniers.json"));
            var paniers = new Paniers(new Random(1));
            paniers.Charger(store.Charger()!);

            var migre = Assert.Single(paniers.Liste);
            Assert.Equal("Panier 1", migre.Nom);
            Assert.Equal(CouleursPanier.Orange, migre.Couleur);
            Assert.True(migre.RemiseBibliotheques);
            Assert.Equal(2, migre.Lignes[0].Quantite);
            Assert.False(string.IsNullOrEmpty(migre.Id));

            store.Enregistrer(paniers.VersEnregistrement());
            Assert.True(File.Exists(store.Chemin));
            Assert.Equal(contenuAncien, File.ReadAllText(ancien.Chemin)); // ancien fichier gardé tel quel
            Assert.Equal("Panier 1", new PaniersStore(store.Chemin).Charger()!.Paniers[0].Nom);
        }
        finally
        {
            Directory.Delete(dossier, true);
        }
    }

    /// <summary>Jusqu'à 6 paniers, il reste toujours une teinte à 30° de toutes les autres (5 × 60° &lt; 360°).</summary>
    [Fact]
    public void Couleurs_aux_teintes_bien_distinctes()
    {
        for (int graine = 0; graine < 200; graine++)
        {
            var paniers = new Paniers(new Random(graine));
            for (int i = 0; i < 5; i++) paniers.Creer();
            var teintes = paniers.Liste.Select(p => CouleursPanier.Teinte(p.Couleur)!.Value).ToList();
            for (int i = 0; i < teintes.Count; i++)
                for (int j = i + 1; j < teintes.Count; j++)
                    Assert.True(CouleursPanier.Ecart(teintes[i], teintes[j]) >= CouleursPanier.EcartMinimal,
                        $"graine {graine} : {paniers.Liste[i].Couleur} et {paniers.Liste[j].Couleur} trop proches");
        }
    }

    [Fact]
    public void Une_place_libre_a_30_degres_est_toujours_trouvee()
    {
        // Paniers à 0°, 60°, 120°, 180° et 240° : seule la zone 270°-330° reste libre.
        var existantes = new[] { 0, 60, 120, 180, 240 }.Select(h => CouleursPanier.DepuisTeinte(h)).ToList();
        for (int graine = 0; graine < 50; graine++)
        {
            var h = CouleursPanier.Teinte(CouleursPanier.Choisir(existantes, new Random(graine)))!.Value;
            Assert.InRange(h, 270, 330);
        }
    }

    [Fact]
    public void Douze_paniers_maximum()
    {
        var paniers = new Paniers(new Random(5));
        for (int i = 0; i < 11; i++) Assert.NotNull(paniers.Creer());
        Assert.Equal(Paniers.Maximum, paniers.Liste.Count);
        Assert.False(paniers.PeutCreer);
        Assert.Null(paniers.Creer());
        Assert.Null(paniers.Creer("Treizième"));
        Assert.Equal(12, paniers.Liste.Count);
        Assert.All(paniers.Liste, p => Assert.Matches("^#[0-9A-F]{6}$", p.Couleur));

        paniers.Supprimer(paniers.Liste[3]);
        Assert.True(paniers.PeutCreer);
        Assert.NotNull(paniers.Creer());
    }

    [Fact]
    public void Un_fichier_de_plus_de_12_paniers_est_charge_en_entier()
    {
        var donnees = new PaniersEnregistres();
        for (int i = 1; i <= 14; i++)
            donnees.Paniers.Add(new PanierEnregistre { Nom = $"P{i}", Couleur = CouleursPanier.DepuisTeinte(i * 25) });
        var paniers = new Paniers(new Random(1));
        paniers.Charger(donnees);
        Assert.Equal(14, paniers.Liste.Count);   // aucune perte
        Assert.False(paniers.PeutCreer);
        Assert.Null(paniers.Creer());
    }

    [Fact]
    public void Couleurs_valides_meme_sans_place_a_30_degres()
    {
        var existantes = Enumerable.Range(0, 12).Select(i => CouleursPanier.DepuisTeinte(i * 30)).ToList();
        var hex = CouleursPanier.Choisir(existantes, new Random(3));
        Assert.Matches("^#[0-9A-F]{6}$", hex);
        var h = CouleursPanier.Teinte(hex)!.Value;
        Assert.InRange(existantes.Min(e => CouleursPanier.Ecart(CouleursPanier.Teinte(e)!.Value, h)), 13, 16); // au milieu de deux
    }

    [Theory]
    [InlineData(0)]
    [InlineData(120)]
    [InlineData(250)]
    public void Teinte_aller_retour_et_texte_blanc_lisible(double teinte)
    {
        var hex = CouleursPanier.DepuisTeinte(teinte);
        Assert.InRange(CouleursPanier.Ecart(CouleursPanier.Teinte(hex)!.Value, teinte), 0, 1.5);
        // Luminosité 45 % : chaque composante reste sous 200, le blanc garde du contraste.
        var rgb = Convert.ToInt32(hex[1..], 16);
        Assert.True(Math.Max(rgb >> 16 & 0xFF, Math.Max(rgb >> 8 & 0xFF, rgb & 0xFF)) < 200);
    }

    [Fact]
    public void Changer_la_couleur_donne_une_autre_teinte()
    {
        var paniers = new Paniers(new Random(4));
        var p = paniers.Premier;
        var avant = CouleursPanier.Teinte(p.Couleur)!.Value;
        paniers.ChangerCouleur(p);
        Assert.True(CouleursPanier.Ecart(avant, CouleursPanier.Teinte(p.Couleur)!.Value) >= CouleursPanier.EcartMinimal - 1);
    }
}

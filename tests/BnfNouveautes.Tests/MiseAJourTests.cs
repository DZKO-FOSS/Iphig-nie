// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Runtime.CompilerServices;
using BnfNouveautes.Core.Bnf;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;
using Xunit;

namespace BnfNouveautes.Tests;

/// <summary>Source de notices simulée : répond à chaque requête CQL par une page, et note les requêtes.</summary>
internal sealed class SourceSimulee : ISourceNotices
{
    private readonly Func<string, SruPage> _reponse;
    public List<string> Requetes { get; } = new();

    public SourceSimulee(Func<string, SruPage> reponse) => _reponse = reponse;

    public async IAsyncEnumerable<SruPage> ParcourirAsync(string requeteCql, [EnumeratorCancellation] CancellationToken ct = default)
    {
        Requetes.Add(requeteCql);
        await Task.Yield();
        yield return _reponse(requeteCql);
    }
}

public class MiseAJourTests
{
    private static readonly DateTime Aujourdhui = new(2026, 12, 10);

    private static Book Livre(string ark, int joursAvant, string titre = "", string langue = "fre") =>
        new() { Ark = ark, RecordId = ark, Titre = titre.Length > 0 ? titre : ark, Langue = langue, DateNotice = Aujourdhui.AddDays(-joursAvant) };

    private static SruPage Page(params Book[] livres) => new(livres.Length, livres, null);

    private static CatalogueLocal Local(int objectif, params Book[] livres) =>
        new() { DerniereMiseAJour = Aujourdhui.AddDays(-3), Objectif = objectif, Livres = livres.ToList() };

    [Fact]
    public void L_objectif_par_defaut_est_de_10000_livres_sur_3_ans_au_plus()
    {
        var maj = new CatalogueUpdater(new SourceSimulee(_ => Page()));
        Assert.Equal(10_000, CatalogueUpdater.ObjectifParDefaut);
        Assert.Equal(10_000, maj.Objectif);
        Assert.True(maj.JoursMaximum >= 3 * 365);
    }

    [Fact]
    public void La_fusion_remplace_par_ARK_retrie_et_garde_l_objectif()
    {
        var existants = new[] { Livre("a", 1), Livre("b", 2), Livre("c", 3), Livre("d", 4) };
        var nouveaux = new[] { Livre("b", 2, "B modifié"), Livre("e", 0), Livre("anglais", 1, langue: "eng"), Livre("vieux", 400) };

        var r = CatalogueUpdater.Fusionner(existants, nouveaux, 4, l => l.VisibleParDefaut);

        // e (aujourd'hui), le livre anglais (masqué, conservé entre deux) et a (hier), B modifié, c ; d et « vieux » sont coupés.
        Assert.Equal(new[] { "e", "anglais", "a", "B modifié", "c" }, r.Select(l => l.Titre));
        Assert.Equal(4, r.Count(l => l.VisibleParDefaut));
        Assert.DoesNotContain(r, l => l.Titre == "b");
    }

    [Fact]
    public async Task Au_lancement_la_mise_a_jour_est_incrementale_avec_deux_jours_de_marge()
    {
        var source = new SourceSimulee(_ => Page(Livre("nouveau", 0), Livre("b", 2, "B corrigé")));
        var maj = new CatalogueUpdater(source) { Objectif = 3, Aujourdhui = () => Aujourdhui };

        var r = await maj.MettreAJourAsync(Local(3, Livre("a", 1), Livre("b", 2), Livre("c", 3)));

        Assert.False(r.Complete);
        Assert.Equal(2, r.NoticesRecues);
        var requete = Assert.Single(source.Requetes);
        Assert.Contains("bib.lastmodificationdate >= \"20261205\"", requete); // dernière mise à jour le 07/12, moins 2 jours
        Assert.Equal(new[] { "nouveau", "a", "B corrigé" }, r.Livres.Select(l => l.Titre));
    }

    [Fact]
    public async Task Trop_de_notices_modifiees_declenchent_un_rechargement_complet()
    {
        var source = new SourceSimulee(q => q.Contains("lastmodificationdate")
            ? new SruPage(CatalogueUpdater.SeuilIncremental + 1, new[] { Livre("x", 0) }, 2)
            : Page(Livre("r1", 0), Livre("r2", 1)));
        var maj = new CatalogueUpdater(source) { Objectif = 2, Aujourdhui = () => Aujourdhui };

        var r = await maj.MettreAJourAsync(Local(2, Livre("a", 1)));

        Assert.True(r.Complete);
        Assert.Contains("notices modifiées", r.Raison);
        Assert.Contains(source.Requetes, q => q.Contains("bib.creationdate"));
        Assert.Equal(new[] { "r1", "r2" }, r.Livres.Select(l => l.Titre));
    }

    [Fact]
    public void Un_catalogue_ancien_ou_construit_pour_moins_de_livres_est_recharge_en_entier()
    {
        var maj = new CatalogueUpdater(new SourceSimulee(_ => Page())) { Aujourdhui = () => Aujourdhui };
        Assert.NotNull(maj.RaisonRechargementComplet(null));
        Assert.NotNull(maj.RaisonRechargementComplet(Local(1000, Livre("a", 1))));                         // ancien objectif
        Assert.NotNull(maj.RaisonRechargementComplet(new CatalogueLocal { Objectif = 10_000, Livres = { Livre("a", 1) } })); // sans date
        Assert.Null(maj.RaisonRechargementComplet(Local(10_000, Livre("a", 1))));
    }

    [Fact]
    public async Task Le_rechargement_complet_remonte_par_fenetres_jusqu_a_l_objectif()
    {
        int n = 0;
        var source = new SourceSimulee(_ => { n++; return Page(Livre($"l{n}a", n * 14), Livre($"l{n}b", n * 14 + 1)); });
        var maj = new CatalogueUpdater(source) { Objectif = 5, Aujourdhui = () => Aujourdhui };

        var livres = await maj.RecupererDerniersLivresAsync();

        Assert.Equal(3, source.Requetes.Count); // 2 + 2 + 2 livres : l'objectif de 5 est atteint à la 3e fenêtre
        Assert.Equal(5, livres.Count);
        Assert.All(source.Requetes, q => Assert.Contains("bib.creationdate", q));
    }

    [Fact]
    public async Task Le_rechargement_complet_donne_les_livres_recus_apres_chaque_fenetre()
    {
        int n = 0;
        var source = new SourceSimulee(_ => { n++; return Page(Livre($"l{n}a", n * 14), Livre($"l{n}b", n * 14 + 1)); });
        var maj = new CatalogueUpdater(source) { Objectif = 5, Aujourdhui = () => Aujourdhui };
        var etapes = new List<(EtatRechargement Etat, List<Book> Livres)>();

        await maj.RecupererDerniersLivresAsync(apresFenetre: (e, l) => etapes.Add((e, l)));

        Assert.Equal(new[] { 2, 4, 5 }, etapes.Select(e => e.Livres.Count));
        Assert.Equal(new[] { Aujourdhui.AddDays(-13), Aujourdhui.AddDays(-27), Aujourdhui.AddDays(-41) }, etapes.Select(e => e.Etat.ProchaineFin));
        Assert.All(etapes, e => Assert.Equal(etapes[0].Etat.Debut, e.Etat.Debut));
    }

    [Fact]
    public async Task Un_rechargement_interrompu_reprend_a_la_fenetre_suivante_puis_relit_les_modifications()
    {
        var source = new SourceSimulee(q => q.Contains("lastmodificationdate")
            ? Page(Livre("recu1", 2, "Recu1 corrigé"))
            : Page(Livre("plus-vieux", 30)));
        var maj = new CatalogueUpdater(source) { Objectif = 3, Aujourdhui = () => Aujourdhui };
        var interrompu = new CatalogueLocal
        {
            DerniereMiseAJour = Aujourdhui.AddDays(-20), Objectif = 3,
            Livres = { Livre("recu1", 2), Livre("recu2", 10), Livre("ancienne-base", 40) },
            RechargementEnCours = new EtatRechargement { Debut = Aujourdhui.AddDays(-1), ProchaineFin = Aujourdhui.AddDays(-13) },
        };

        Assert.NotNull(maj.RaisonRechargementComplet(interrompu));
        var r = await maj.MettreAJourAsync(interrompu);

        Assert.True(r.Complete);
        // Reprise à la fenêtre qui finit le 27/11 (exclu), pas depuis aujourd'hui.
        Assert.Contains("bib.creationdate < \"20261127\"", source.Requetes[0]);
        // Puis relecture des notices modifiées depuis le début du rechargement (moins 2 jours de marge).
        Assert.Contains("bib.lastmodificationdate >= \"20261207\"", source.Requetes[^1]);
        // Les livres reçus avant l'interruption sont gardés (et mis à jour), l'ancienne base est remplacée.
        Assert.Equal(new[] { "Recu1 corrigé", "recu2", "plus-vieux" }, r.Livres.Select(l => l.Titre));
    }

    [Fact]
    public async Task Le_rechargement_complet_s_arrete_a_3_ans()
    {
        var source = new SourceSimulee(_ => Page());
        var maj = new CatalogueUpdater(source) { Objectif = 10, Aujourdhui = () => Aujourdhui };

        var livres = await maj.RecupererDerniersLivresAsync();

        Assert.Empty(livres);
        Assert.Equal((int)Math.Ceiling(maj.JoursMaximum / 14.0), source.Requetes.Count);
    }
}

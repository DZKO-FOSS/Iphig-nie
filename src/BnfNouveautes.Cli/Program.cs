// SPDX-License-Identifier: AGPL-3.0-or-later
// Outil en ligne de commande pour tester la récupération BnF sans interface graphique.
// Usage : dotnet run --project src/BnfNouveautes.Cli -- [nombre] [fichier.json]
//         dotnet run --project src/BnfNouveautes.Cli -- stats [fichier.json]   (statistiques du fichier local, sans téléchargement)
//         dotnet run --project src/BnfNouveautes.Cli -- incremental [fichier.json]   (mise à jour comme au lancement de l'application)
//         dotnet run --project src/BnfNouveautes.Cli -- enrichir [n]   (compléments Sudoc / Google Books de n livres, statistiques)
//         dotnet run --project src/BnfNouveautes.Cli -- decouvrir      (livres du Sudoc absents de la BnF, statistiques)
// Le dossier de données peut être changé avec la variable BNFNOUVEAUTES_DOSSIER (par exemple pour travailler sur une copie).
using System.Text;
using BnfNouveautes.Core.Bnf;
using BnfNouveautes.Core.Enrichissement;
using BnfNouveautes.Core.Models;
using BnfNouveautes.Core.Storage;

Console.OutputEncoding = Encoding.UTF8;

if (args.Length > 0 && args[0] == "stats")
{
    var local = await new CatalogueStore(args.Length > 1 ? args[1] : null).ChargerAsync();
    if (local == null) { Console.WriteLine("Aucun catalogue local."); return; }
    Console.WriteLine($"{local.Livres.Count} livres · base mise à jour le {local.DerniereMiseAJour:dd/MM/yyyy HH:mm}");
    Console.WriteLine($"Avec public visé renseigné : {local.Livres.Count(l => l.CodePublic.Length > 0)}");
    AfficherFamilles(local.Livres);
    return;
}

if (args.Length > 0 && args[0] == "enrichir")
{
    // Cherche les compléments Sudoc / Google Books de n aEnrichir (les plus récents d'abord) et affiche les statistiques par source.
    int combien = args.Length > 1 && int.TryParse(args[1], out var nb) ? nb : 200;
    var local = await new CatalogueStore().ChargerAsync();
    if (local == null) { Console.WriteLine("Aucun catalogue local."); return; }
    var storeEnr = new StoreComplements();
    var complements = storeEnr.Charger();
    using var sudoc = new SudocClient();
    using var google = new GoogleBooksClient();
    var service = ServiceEnrichissement.Creer(complements, sudoc, google);
    var aEnrichir = local.Livres.Where(l => l.VisibleParDefaut && ServiceEnrichissement.Ean(l).Length > 0).Take(combien).ToList();
    var chronoEnr = System.Diagnostics.Stopwatch.StartNew();
    int fait = 0;
    foreach (var l in aEnrichir)
    {
        l.Complement = await service.EnrichirAsync(l);
        if (++fait % 20 == 0) { Console.WriteLine($"{fait} / {aEnrichir.Count} livres ({chronoEnr.Elapsed:mm\\:ss})"); storeEnr.Enregistrer(service.Tous()); }
    }
    storeEnr.Enregistrer(service.Tous());
    Console.WriteLine();
    Console.WriteLine($"{aEnrichir.Count} livres consultés en {chronoEnr.Elapsed:mm\\:ss} · clé Google : {(google.AvecCle ? "oui" : "non")}");
    foreach (var (nom, choix) in new (string, Func<Complement, DonneesSource?>)[] { (Sources.Sudoc, c => c.Sudoc), (Sources.GoogleBooks, c => c.Google) })
    {
        var d = aEnrichir.Select(l => l.Complement is { } c ? choix(c) : null).ToList();
        string Pct(int n) => $"{n} ({100.0 * n / Math.Max(1, aEnrichir.Count):0} %)";
        Console.WriteLine($"{nom,-13} trouvés {Pct(d.Count(x => x?.Statut == StatutRecherche.Trouve))} · absents {Pct(d.Count(x => x?.Statut == StatutRecherche.Absent))} · erreurs {Pct(d.Count(x => x?.Statut == StatutRecherche.Erreur))}"
            + (d.FirstOrDefault(x => x?.Erreur.Length > 0)?.Erreur is { } err ? $" (ex. : {err})" : ""));
    }
    Console.WriteLine("Champs gagnés (vides à la BnF, remplis par une source externe) :");
    var ajouts = aEnrichir.SelectMany(l => l.Ajouts).ToList();
    foreach (var g in ajouts.GroupBy(a => (a.Champ, a.Source)).OrderBy(g => g.Key.Champ))
        Console.WriteLine($"  {g.Key.Champ,-20} {g.Key.Source,-13} {g.Count(),4}  ({100.0 * g.Count() / aEnrichir.Count:0} % des livres)");
    Console.WriteLine($"Livres avec au moins un complément : {aEnrichir.Count(l => l.Ajouts.Count > 0)} / {aEnrichir.Count}");
    return;
}

if (args.Length > 0 && args[0] == "decouvrir")
{
    // Cherche dans le Sudoc les livres absents de la BnF sur la même fenêtre de dates, et les enregistre.
    var local = await new CatalogueStore().ChargerAsync();
    if (local == null || local.Livres.Count == 0) { Console.WriteLine("Aucun catalogue local."); return; }
    var depuis = local.Livres.Min(l => l.DateNotice) ?? DateTime.Today.AddYears(-1);
    var eans = local.Livres.Select(ServiceEnrichissement.Ean).Where(e => e.Length > 0).ToHashSet();
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("BnfNouveautes-Prototype/0.1");
    var decouverte = new DecouverteSudoc(http);
    var chronoDec = System.Diagnostics.Stopwatch.StartNew();
    int derniere = 0;
    var trouves = await decouverte.DecouvrirAsync(depuis, eans, DateTime.Today,
        new Progress<ProgressionDecouverte>(p => { if (p.Requetes != derniere && p.Requetes % 10 == 0) { derniere = p.Requetes; Console.WriteLine($"[{chronoDec.Elapsed:mm\\:ss}] {p.Message}"); } }));
    var storeExt = new StoreLivresExternes();
    var externes = storeExt.Charger();
    externes.Sudoc = trouves;
    externes.DerniereDecouverteSudoc = DateTime.Now;
    storeExt.Enregistrer(externes);
    var visibles = trouves.Where(l => l.VisibleParDefaut).ToList();
    Console.WriteLine();
    Console.WriteLine($"Fenêtre : notices créées depuis le {depuis:dd/MM/yyyy} · durée {chronoDec.Elapsed:mm\\:ss}");
    Console.WriteLine($"Livres Sudoc absents de la BnF retenus : {trouves.Count} (plafond {decouverte.Plafond}), dont {visibles.Count} visibles par défaut");
    Console.WriteLine($"Qualité : sans éditeur {trouves.Count(l => l.Editeurs.Count == 0)} · sans auteur {trouves.Count(l => l.Auteurs.Count == 0)} · sans prix {trouves.Count(l => l.PrixEuros == null)} · sans résumé {trouves.Count(l => l.Resume.Length == 0)} · sans rubrique {trouves.Count(l => l.CodeGenre.Length == 0)} · jeunesse {trouves.Count(l => l.EstJeunesse)} · guides {trouves.Count(l => l.EstGuideTouristique)}");
    Console.WriteLine($"Notices du {trouves.Min(l => l.DateNotice):dd/MM/yyyy} au {trouves.Max(l => l.DateNotice):dd/MM/yyyy}");
    var fusion = FusionSources.Fusionner(local.Livres, trouves);
    Console.WriteLine($"Liste fusionnée : {fusion.Count} livres ({local.Livres.Count} BnF + {fusion.Count - local.Livres.Count} Sudoc)");
    AfficherFamilles(trouves);
    return;
}

if (args.Length > 0 && args[0] == "incremental")
{
    // Même mise à jour qu'au lancement de l'application (incrémentale si possible).
    var storeInc = new CatalogueStore(args.Length > 1 ? args[1] : null);
    var avant = await storeInc.ChargerAsync();
    var debutInc = DateTime.Now;
    using var clientInc = new BnfSruClient();
    var majInc = new CatalogueUpdater(clientInc);
    var r = await majInc.MettreAJourAsync(avant, new Progress<ProgressionMiseAJour>(p => Console.WriteLine(p.Message)));
    await storeInc.EnregistrerAsync(new CatalogueLocal { DerniereMiseAJour = debutInc, Objectif = majInc.Objectif, Livres = r.Livres });
    Console.WriteLine($"{(r.Complete ? $"Rechargement complet ({r.Raison})" : "Mise à jour incrémentale")} : {r.NoticesRecues} notices reçues en {r.Duree.TotalSeconds:0.0} s · {r.Livres.Count} livres, dont {r.Livres.Count(l => l.VisibleParDefaut)} visibles.");
    return;
}

int objectif = args.Length > 0 && int.TryParse(args[0], out var n) ? n : CatalogueUpdater.ObjectifParDefaut;
string? chemin = args.Length > 1 ? args[1] : null;

var chrono = System.Diagnostics.Stopwatch.StartNew();
var debut = DateTime.Now;
using var client = new BnfSruClient();
var updater = new CatalogueUpdater(client) { Objectif = objectif };
var progress = new Progress<ProgressionMiseAJour>(p => Console.WriteLine(p.Message));
var livres = await updater.RecupererDerniersLivresAsync(progress);

var store = new CatalogueStore(chemin);
await store.EnregistrerAsync(new CatalogueLocal { DerniereMiseAJour = debut, Objectif = objectif, Livres = livres });

Console.WriteLine();
Console.WriteLine($"{livres.Count} livres enregistrés dans {store.Chemin} en {chrono.Elapsed:mm\\:ss} ({new FileInfo(store.Chemin).Length / 1024.0 / 1024.0:0.0} Mo)");
if (livres.Count > 0)
    Console.WriteLine($"Notices du {livres.Min(l => l.DateNotice):dd/MM/yyyy} au {livres.Max(l => l.DateNotice):dd/MM/yyyy}");
Console.WriteLine($"Visibles par défaut : {livres.Count(l => l.VisibleParDefaut)} · guides touristiques masqués : {livres.Count(l => l.EstGuideTouristique)} · langue étrangère masqués : {livres.Count(l => !l.EstEnFrancais)}");
Console.WriteLine($"Avec auteur : {livres.Count(l => l.Auteurs.Count > 0)} · avec éditeur : {livres.Count(l => l.Editeurs.Count > 0)} · avec prix : {livres.Count(l => l.PrixEuros != null)} · avec genre : {livres.Count(l => l.CodeGenre.Length > 0)}");
Console.WriteLine();
Console.WriteLine("Genres les plus représentés :");
foreach (var g in livres.GroupBy(l => l.GenreAffichage).OrderByDescending(g => g.Count()).Take(10))
    Console.WriteLine($"  {g.Count(),4}  {g.Key}");
AfficherFamilles(livres);
Console.WriteLine();
Console.WriteLine("Les 5 plus récents :");
foreach (var l in livres.Take(5))
    Console.WriteLine($"  {l.DateNotice:dd/MM} · {l.TitreComplet} · {l.AuteursAffichage} · {l.EditeursAffichage} · {l.PrixDeclare}");

static void AfficherFamilles(List<Book> livres)
{
    var visibles = livres.Where(l => l.VisibleParDefaut).ToList();
    Console.WriteLine();
    Console.WriteLine($"Livres visibles par défaut : {visibles.Count} · dont jeunesse : {visibles.Count(l => l.EstJeunesse)}" +
                      $" (public visé : {visibles.Count(l => l.CodePublic.Length > 0 && "abcdej".Contains(l.CodePublic[0]))}," +
                      $" rubrique 809 : {visibles.Count(l => l.CodeGenre == "809")}," +
                      $" RAMEAU « Ouvrages pour la jeunesse » : {visibles.Count(l => FamillesGenre.EstJeunesse(l.FormesRameau))})");
    Console.WriteLine("Classification en 12 genres (livres visibles par défaut) :");
    var parFamille = visibles.GroupBy(l => l.FamilleGenre).ToDictionary(g => g.Key, g => g.Count());
    foreach (var f in FamillesGenre.Liste.Append(FamillesGenre.NonClasse))
        Console.WriteLine($"  {parFamille.GetValueOrDefault(f),4}  {f}");
}

// SPDX-License-Identifier: AGPL-3.0-or-later
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Enrichissement;

/// <summary>Bilan d'un import de notices (fichier UNIMARC ISO 2709 ou panier Moccam).</summary>
public sealed record BilanImport(int Lues, int Ajoutees, int MisesAJour, int Completees, int Ignorees)
{
    public string Resume =>
        $"{Lues} notice(s) lue(s) : {Ajoutees} livre(s) ajouté(s) à la liste"
        + (MisesAJour > 0 ? $", {MisesAJour} déjà importé(s) mis à jour" : "")
        + $", {Completees} notice(s) existante(s) complétée(s), {Ignorees} ignorée(s) (sans ISBN valide ou illisibles).";
}

/// <summary>
/// Fusion de notices importées avec le catalogue, par EAN, la BnF d'abord :
/// un livre déjà présent (BnF ou Sudoc) est seulement complété (champs vides) ; un livre absent est ajouté à la liste
/// avec la source indiquée (« Moccam »). Les livres ajoutés sont gardés dans livres-externes.json.
/// </summary>
public static class ImportNotices
{
    public static BilanImport Importer(LectureIso2709 lecture, IEnumerable<Book> bnf, LivresExternes externes,
        ServiceEnrichissement service, DateTime date)
    {
        var connus = bnf.Concat(externes.Sudoc).Select(ServiceEnrichissement.Ean).Where(e => e.Length > 0).ToHashSet();
        var importes = externes.Importes.Select((l, i) => (Ean: ServiceEnrichissement.Ean(l), i))
            .Where(x => x.Ean.Length > 0).GroupBy(x => x.Ean).ToDictionary(g => g.Key, g => g.First().i);

        int ajoutees = 0, misesAJour = 0, ignorees = lecture.NoticesIgnorees;
        var aCompleter = new List<Book>();
        var vus = new HashSet<string>();
        foreach (var notice in lecture.Livres)
        {
            var ean = ServiceEnrichissement.Ean(notice);
            if (ean.Length == 0 || !vus.Add(ean)) { ignorees++; continue; }
            if (connus.Contains(ean)) { aCompleter.Add(notice); continue; }

            notice.DateNotice ??= date;
            if (importes.TryGetValue(ean, out var i))
            {
                externes.Importes[i] = notice;
                misesAJour++;
            }
            else
            {
                importes[ean] = externes.Importes.Count;
                externes.Importes.Add(notice);
                ajoutees++;
            }
        }
        int completees = service.AjouterNotices(aCompleter, n => Complement.DepuisNotice(n, date));
        return new BilanImport(lecture.NoticesLues, ajoutees, misesAJour, completees, ignorees);
    }
}

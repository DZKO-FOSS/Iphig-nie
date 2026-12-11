// SPDX-License-Identifier: AGPL-3.0-or-later
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Bnf;

/// <summary>
/// Classification simplifiée en 12 genres, regroupant les rubriques du cadre de classement
/// de la Bibliographie nationale française (zone 686). Les livres pour la jeunesse
/// (<see cref="Book.EstJeunesse"/>) sont classés en Jeunesse quel que soit leur code.
/// </summary>
public static class FamillesGenre
{
    public const string RomansFiction = "Romans & fiction";
    public const string Litterature = "Littérature (poésie, théâtre, essais)";
    public const string BandeDessinee = "Bande dessinée";
    public const string Jeunesse = "Jeunesse";
    public const string Arts = "Arts & beaux livres";
    public const string Histoire = "Histoire";
    public const string Biographies = "Biographies & témoignages";
    public const string Voyages = "Voyages & tourisme";
    public const string Philosophie = "Philosophie, religion & psychologie";
    public const string Societe = "Société, droit & économie";
    public const string Sciences = "Sciences & techniques";
    public const string ViePratique = "Vie pratique & loisirs";

    /// <summary>Hors des 12 genres : code « AE », vide ou inconnu.</summary>
    public const string NonClasse = "Non classé";

    /// <summary>Les 12 genres, dans l'ordre d'affichage.</summary>
    public static readonly IReadOnlyList<string> Liste = new[]
    {
        RomansFiction, Litterature, BandeDessinee, Jeunesse, Arts, Histoire,
        Biographies, Voyages, Philosophie, Societe, Sciences, ViePratique,
    };

    private static readonly IReadOnlyDictionary<string, string> ParCode = Construire(new()
    {
        [RomansFiction] = "803 840",
        [Litterature] = "800 801 802 804",
        [BandeDessinee] = "805",
        [Jeunesse] = "809",
        [Arts] = "700 710 720 730 740 750 760 770 780 791 792",
        [Histoire] = "900 930 940 944 950 960 970 980 990",
        [Biographies] = "920",
        [Voyages] = "910",
        [Philosophie] = "100 130 150 200 220 290",
        [Societe] = "000 010 020 030 060 070 090 300 320 330 340 350 355 360 370 380 390 400 650",
        [Sciences] = "004 500 510 520 530 540 550 560 570 580 590 600 610 620 660 670 690",
        [ViePratique] = "630 640 680 790 793 796",
    });

    private static Dictionary<string, string> Construire(Dictionary<string, string> codesParFamille)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (famille, codes) in codesParFamille)
            foreach (var code in codes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                d.Add(code, famille);
        return d;
    }

    /// <summary>Vrai si l'un des genres/formes RAMEAU désigne un ouvrage pour la jeunesse.</summary>
    public static bool EstJeunesse(IEnumerable<string>? formesRameau) =>
        formesRameau?.Any(f => f.TrimStart().StartsWith("Ouvrages pour la jeunesse", StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>
    /// Genre (parmi les 12) d'une rubrique du cadre de classement, ou « Non classé ».
    /// Un livre pour la jeunesse est toujours classé en Jeunesse, quel que soit son code.
    /// </summary>
    public static string Famille(string? code, bool jeunesse)
    {
        if (jeunesse) return Jeunesse;
        if (string.IsNullOrWhiteSpace(code)) return NonClasse;
        return ParCode.TryGetValue(code.Trim(), out var f) ? f : NonClasse;
    }

    /// <summary>Genre d'une rubrique, avec la règle jeunesse du genre/forme RAMEAU « Ouvrages pour la jeunesse ».</summary>
    public static string Famille(string? code, IEnumerable<string>? formesRameau = null) =>
        Famille(code, EstJeunesse(formesRameau));

    /// <summary>Genre d'un livre (règle jeunesse complète : public visé, rubrique 809, RAMEAU).</summary>
    public static string Famille(Book livre) => Famille(livre.CodeGenre, livre.EstJeunesse);

    /// <summary>Rang d'affichage (0 à 11 pour les 12 genres, 12 pour « Non classé »).</summary>
    public static int Ordre(string famille)
    {
        for (int i = 0; i < Liste.Count; i++)
            if (Liste[i] == famille) return i;
        return Liste.Count;
    }
}

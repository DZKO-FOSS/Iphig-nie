// SPDX-License-Identifier: AGPL-3.0-or-later
namespace BnfNouveautes.Core.Bnf;

/// <summary>
/// Cadre de classement de la Bibliographie nationale française – Livres (zone UNIMARC 686).
/// Source : https://www.bnf.fr/sites/default/files/2018-11/intermarc_ref_cdc_livres.pdf
/// complété des rubriques 840 et 950 à 990 (https://www.bnf.fr/sites/default/files/2018-11/pb-CDC_ImprNum.pdf).
/// </summary>
public static class CadreClassement
{
    public static readonly IReadOnlyDictionary<string, string> Libelles = new Dictionary<string, string>
    {
        ["000"] = "Généralités",
        ["004"] = "Informatique",
        ["010"] = "Bibliographie",
        ["020"] = "Sciences de l'information",
        ["030"] = "Encyclopédies générales",
        ["060"] = "Organisations à vocation savante",
        ["070"] = "Presse et édition",
        ["090"] = "Bibliophilie",
        ["100"] = "Philosophie",
        ["130"] = "Ésotérisme, phénomènes paranormaux",
        ["150"] = "Psychologie, psychanalyse",
        ["200"] = "Religion (ouvrages généraux et comparatifs)",
        ["220"] = "Bible, judaïsme, christianisme",
        ["290"] = "Islam, religions orientales et anciennes, autres religions",
        ["300"] = "Sciences sociales",
        ["320"] = "Sciences politiques",
        ["330"] = "Économie",
        ["340"] = "Droit",
        ["350"] = "Administration publique",
        ["355"] = "Art et science militaires",
        ["360"] = "Problèmes et services sociaux",
        ["370"] = "Éducation et enseignement",
        ["380"] = "Commerce, communication, transports",
        ["390"] = "Ethnologie, anthropologie, folklore",
        ["400"] = "Langues et linguistique",
        ["500"] = "Sciences (généralités)",
        ["510"] = "Mathématiques",
        ["520"] = "Astronomie",
        ["530"] = "Physique",
        ["540"] = "Chimie, minéralogie, cristallographie",
        ["550"] = "Sciences de la Terre",
        ["560"] = "Paléontologie",
        ["570"] = "Sciences de la vie",
        ["580"] = "Botanique",
        ["590"] = "Zoologie",
        ["600"] = "Sciences appliquées",
        ["610"] = "Sciences médicales et paramédicales",
        ["620"] = "Sciences de l'ingénieur",
        ["630"] = "Agriculture, élevage",
        ["640"] = "Économie domestique, hôtellerie",
        ["650"] = "Gestion et organisation de l'entreprise",
        ["660"] = "Génie chimique et technologies connexes",
        ["670"] = "Industries",
        ["680"] = "Métiers divers",
        ["690"] = "Bâtiment",
        ["700"] = "Arts",
        ["710"] = "Urbanisme",
        ["720"] = "Architecture",
        ["730"] = "Arts plastiques, sculpture",
        ["740"] = "Dessin, arts décoratifs, artisanat d'art",
        ["750"] = "Peinture",
        ["760"] = "Arts graphiques",
        ["770"] = "Photographie",
        ["780"] = "Musique",
        ["790"] = "Spectacles et loisirs (généralités)",
        ["791"] = "Audiovisuel",
        ["792"] = "Représentations scéniques",
        ["793"] = "Jeux",
        ["796"] = "Sports",
        ["800"] = "Histoire et critique littéraires",
        ["801"] = "Poésie",
        ["802"] = "Théâtre",
        ["803"] = "Romans et fiction romanesque",
        ["804"] = "Essais littéraires et écrits divers",
        ["805"] = "Bandes dessinées",
        ["809"] = "Littérature pour la jeunesse",
        ["840"] = "Littérature française",
        ["900"] = "Histoire et géographie (généralités)",
        ["910"] = "Géographie, tourisme (guides) et voyages",
        ["920"] = "Biographies et généalogie",
        ["930"] = "Préhistoire et histoire ancienne",
        ["940"] = "Histoire médiévale, moderne et contemporaine (sauf la France)",
        ["944"] = "Histoire de la France (depuis 486)",
        ["950"] = "Histoire de l'Asie",
        ["960"] = "Histoire de l'Afrique",
        ["970"] = "Histoire de l'Amérique du Nord",
        ["980"] = "Histoire de l'Amérique du Sud",
        ["990"] = "Histoire des autres parties du monde, Océanie",
        // Code non documenté dans le cadre publié : constaté sur des notices de petits
        // éditeurs et d'autoédition non encore classées par la BnF.
        ["AE"] = "Non classé (autoédition / petits éditeurs)",
    };

    public static string Libelle(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "Non classé";
        return Libelles.TryGetValue(code.Trim(), out var l) ? l : $"Rubrique {code.Trim()}";
    }
}

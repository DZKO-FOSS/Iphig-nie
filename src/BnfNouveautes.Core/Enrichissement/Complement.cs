// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json.Serialization;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Enrichissement;

/// <summary>Noms des sources, tels qu'affichés.</summary>
public static class Sources
{
    public const string Bnf = "BnF";
    public const string Sudoc = "Sudoc";
    public const string GoogleBooks = "Google Books";
    public const string Moccam = "Moccam";
}

/// <summary>Noms des champs complétés, tels qu'affichés dans la section « Compléments ».</summary>
public static class Champs
{
    public const string Resume = "Résumé";
    public const string Sujets = "Sujets";
    public const string Pages = "Pages";
    public const string Prix = "Prix";
    public const string Categories = "Catégories";
    public const string Bibliotheques = "Bibliothèques Sudoc";
}

public enum StatutRecherche
{
    /// <summary>Pas encore cherché.</summary>
    NonCherche,
    Trouve,
    Absent,
    /// <summary>Erreur réseau, quota dépassé… : à réessayer plus tard.</summary>
    Erreur,
}

/// <summary>Une valeur apportée par une source externe, là où la notice d'origine était vide.</summary>
public sealed record ValeurAjoutee(string Champ, string Valeur, string Source);

/// <summary>Données lues dans une source externe pour un livre (seuls les champs utiles sont gardés).</summary>
public sealed class DonneesSource
{
    public StatutRecherche Statut { get; set; }

    /// <summary>Date de la dernière recherche (réussie ou non).</summary>
    public DateTime? Date { get; set; }

    /// <summary>Identifiant dans la source : PPN Sudoc, identifiant de volume Google Books.</summary>
    public string Identifiant { get; set; } = "";

    public string Resume { get; set; } = "";
    public List<string> Sujets { get; set; } = new();
    public List<string> Categories { get; set; } = new();
    public int? Pages { get; set; }
    public decimal? PrixEuros { get; set; }
    public string DatePublication { get; set; } = "";
    public string Langue { get; set; } = "";

    /// <summary>Sudoc : nombre de bibliothèques détentrices (zone 930, par RCR distinct).</summary>
    public int? Bibliotheques { get; set; }

    /// <summary>Google Books : lien de la vignette.</summary>
    public string Vignette { get; set; } = "";

    /// <summary>Message de la dernière erreur.</summary>
    public string Erreur { get; set; } = "";
}

/// <summary>
/// Compléments d'un livre (clé : EAN). La notice d'origine n'est jamais modifiée :
/// les valeurs ajoutées sont calculées à l'affichage, seulement pour les champs vides.
/// Ordre de priorité pour les données bibliographiques : Sudoc, Moccam, puis Google Books.
/// </summary>
public sealed class Complement
{
    public string Ean { get; set; } = "";
    public DonneesSource? Sudoc { get; set; }
    public DonneesSource? Google { get; set; }

    /// <summary>Notice Moccam importée (fichier ISO 2709 ou web service).</summary>
    public DonneesSource? Moccam { get; set; }

    [JsonIgnore]
    private IEnumerable<(DonneesSource Donnees, string Source)> Trouvees
    {
        get
        {
            if (Sudoc is { Statut: StatutRecherche.Trouve }) yield return (Sudoc, Sources.Sudoc);
            if (Moccam is { Statut: StatutRecherche.Trouve }) yield return (Moccam, Sources.Moccam);
            if (Google is { Statut: StatutRecherche.Trouve }) yield return (Google, Sources.GoogleBooks);
        }
    }

    public List<ValeurAjoutee> ValeursAjoutees(Book livre)
    {
        var r = new List<ValeurAjoutee>();
        var sources = Trouvees.ToList();

        if (livre.Resume.Length == 0 && sources.FirstOrDefault(s => s.Donnees.Resume.Length > 0) is { Donnees: not null } res)
            r.Add(new(Champs.Resume, res.Donnees.Resume, res.Source));

        if (livre.Sujets.Count == 0 && sources.FirstOrDefault(s => s.Donnees.Sujets.Count > 0) is { Donnees: not null } suj)
            r.Add(new(Champs.Sujets, string.Join(" ; ", suj.Donnees.Sujets), suj.Source));

        if (livre.PagesNotice == null && sources.FirstOrDefault(s => s.Donnees.Pages is > 0) is { Donnees: not null } pag)
            r.Add(new(Champs.Pages, pag.Donnees.Pages!.Value.ToString(), pag.Source));

        if (PrixComplementaire(livre) is { } prix)
            r.Add(new(Champs.Prix, prix.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + " €",
                sources.First(s => s.Donnees.PrixEuros == prix).Source));

        if (Google is { Statut: StatutRecherche.Trouve, Categories.Count: > 0 })
            r.Add(new(Champs.Categories, string.Join(" ; ", Google.Categories), Sources.GoogleBooks));

        if (Sudoc is { Statut: StatutRecherche.Trouve, Bibliotheques: { } n })
            r.Add(new(Champs.Bibliotheques, n.ToString(), Sources.Sudoc));

        return r;
    }

    /// <summary>Prix public (Sudoc, Moccam, puis Google Books) quand la notice d'origine n'en déclare pas.</summary>
    public decimal? PrixComplementaire(Book livre) =>
        livre.PrixEuros != null ? null : Trouvees.Select(s => s.Donnees.PrixEuros).FirstOrDefault(p => p is > 0);

    /// <summary>Données d'une notice lue dans une autre source (fichier UNIMARC, Moccam…), pour compléter une notice BnF.</summary>
    public static DonneesSource DepuisNotice(Book notice, DateTime date) => new()
    {
        Statut = StatutRecherche.Trouve,
        Date = date,
        Identifiant = notice.RecordId,
        Resume = notice.Resume,
        Sujets = notice.Sujets.ToList(),
        Pages = notice.PagesNotice,
        PrixEuros = notice.PrixEuros,
        DatePublication = notice.DatePublication,
        Langue = notice.Langue,
    };
}
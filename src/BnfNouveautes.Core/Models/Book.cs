// SPDX-License-Identifier: AGPL-3.0-or-later
using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BnfNouveautes.Core.Enrichissement;

namespace BnfNouveautes.Core.Models;

/// <summary>
/// Un livre tel qu'extrait d'une notice UNIMARC de la Bibliographie nationale française
/// (ou, si la découverte est activée, du Sudoc).
/// Classe simple sérialisée telle quelle dans le fichier JSON local. Les compléments Sudoc / Google Books
/// sont rangés à part (enrichissements.json) et rattachés en mémoire par <see cref="Complement"/>.
/// </summary>
public sealed class Book : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Catalogue d'origine de la notice : vide = BnF (anciens fichiers), sinon "BnF" ou "Sudoc".</summary>
    public string Origine { get; set; } = "";

    [JsonIgnore]
    public string OrigineEffective => Origine.Length > 0 ? Origine : Sources.Bnf;

    private Complement? _complement;

    /// <summary>Compléments Sudoc / Google Books (null tant qu'ils n'ont pas été cherchés).</summary>
    [JsonIgnore]
    public Complement? Complement
    {
        get => _complement;
        set
        {
            _complement = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); // toutes les propriétés affichées
        }
    }

    /// <summary>Valeurs apportées par Sudoc / Google Books là où la notice d'origine est vide, avec leur source.</summary>
    [JsonIgnore]
    public IReadOnlyList<ValeurAjoutee> Ajouts => (IReadOnlyList<ValeurAjoutee>?)Complement?.ValeursAjoutees(this) ?? Array.Empty<ValeurAjoutee>();

    /// <summary>Nombre de bibliothèques du réseau Sudoc qui possèdent le livre (null : inconnu).</summary>
    [JsonIgnore]
    public int? BibliothequesSudoc => Complement?.Sudoc?.Bibliotheques;

    /// <summary>Sources de la fiche affichée : origine, puis compléments effectivement utilisés.</summary>
    [JsonIgnore]
    public string SourcesAffichage =>
        string.Join(" + ", new[] { OrigineEffective }.Concat(Ajouts.Select(a => a.Source)).Distinct());

    /// <summary>Nombre de pages lu dans la description physique (zone 215), ex. « 1 vol. (250 p.) ».</summary>
    [JsonIgnore]
    public int? PagesNotice => PagesDepuis(Description);

    public static int? PagesDepuis(string? description)
    {
        var m = Regex.Match(description ?? "", @"(\d+)\s*(?:p\.|pages)", RegexOptions.IgnoreCase);
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) && n > 0 ? n : null;
    }

    /// <summary>Résumé de la notice, sinon celui du Sudoc ou de Google Books.</summary>
    [JsonIgnore]
    public string ResumeAffiche => Resume.Length > 0 ? Resume : Ajouts.FirstOrDefault(a => a.Champ == Champs.Resume)?.Valeur ?? "";

    /// <summary>Prix déclaré à la BnF, sinon prix du Sudoc ou de Google Books.</summary>
    [JsonIgnore]
    public decimal? PrixAffiche => PrixEuros ?? (Complement?.PrixComplementaire(this));

    /// <summary>Identifiant pérenne ARK, ex. "ark:/12148/cb48859755c".</summary>
    public string Ark { get; set; } = "";

    /// <summary>Numéro de notice BnF (FRBNF...).</summary>
    public string RecordId { get; set; } = "";

    public string Isbn { get; set; } = "";
    public string Ean { get; set; } = "";

    public string Titre { get; set; } = "";
    public string ComplementTitre { get; set; } = "";
    public string MentionResponsabilite { get; set; } = "";

    /// <summary>Auteurs principaux et co-auteurs (zones 700, 701, 710, 711), "Prénom Nom".</summary>
    public List<string> Auteurs { get; set; } = new();

    /// <summary>Autres contributeurs (zone 702) avec leur rôle, ex. "Jean Dupont (traducteur)".</summary>
    public List<string> Contributeurs { get; set; } = new();

    public List<string> Editeurs { get; set; } = new();
    public string LieuPublication { get; set; } = "";
    public string DatePublication { get; set; } = "";
    public int? AnneePublication { get; set; }

    public string Collection { get; set; } = "";
    public string Edition { get; set; } = "";
    public string Description { get; set; } = "";
    public string Reliure { get; set; } = "";
    public string Langue { get; set; } = "";

    /// <summary>Prix tel que déclaré au dépôt légal (texte brut, ex. "8,90 EUR").</summary>
    public string PrixDeclare { get; set; } = "";

    /// <summary>Prix déclaré converti en nombre quand il est en euros.</summary>
    public decimal? PrixEuros { get; set; }

    /// <summary>Code du cadre de classement de la Bibliographie nationale française (zone 686), ex. "803".</summary>
    public string CodeGenre { get; set; } = "";

    /// <summary>Libellé de la rubrique du cadre de classement, ex. "Romans et fiction romanesque".</summary>
    public string Genre { get; set; } = "";

    /// <summary>Genre/forme RAMEAU (zone 608), ex. "Guides touristiques et de visite".</summary>
    public List<string> FormesRameau { get; set; } = new();

    /// <summary>Sujets RAMEAU (zones 600 à 607).</summary>
    public List<string> Sujets { get; set; } = new();

    /// <summary>
    /// Public visé (zone 100 $a, positions 17-19), ex. "a" jeunesse, "m" adulte grand public, "k" adulte spécialisé.
    /// Vide pour les catalogues enregistrés avant l'ajout de ce champ (rempli à la mise à jour suivante).
    /// </summary>
    public string CodePublic { get; set; } = "";

    public string Dewey { get; set; } = "";
    public string Resume { get; set; } = "";

    /// <summary>Vrai si la notice signale une première de couverture numérisée (zone 856).</summary>
    public bool ACouverture { get; set; }

    /// <summary>Date de création de la notice dans le catalogue BnF.</summary>
    public DateTime? DateNotice { get; set; }

    // ---- Propriétés calculées (non sérialisées) ----

    /// <summary>Guide touristique : genre/forme RAMEAU « Guides touristiques et de visite ».</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EstGuideTouristique => FormesRameau.Any(f => f.StartsWith("Guides touristiques", StringComparison.OrdinalIgnoreCase));

    /// <summary>Vrai si le livre est (au moins en partie) en français, ou si la langue n'est pas renseignée.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EstEnFrancais => string.IsNullOrWhiteSpace(Langue) || Langue.Contains("fre", StringComparison.OrdinalIgnoreCase);

    /// <summary>Livre affiché par défaut (ni guide touristique, ni en langue étrangère).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool VisibleParDefaut => !EstGuideTouristique && EstEnFrancais;

    [System.Text.Json.Serialization.JsonIgnore]
    public string AuteursAffichage => Auteurs.Count > 0 ? string.Join(" ; ", Auteurs) : MentionResponsabilite;

    [System.Text.Json.Serialization.JsonIgnore]
    public string EditeursAffichage => string.Join(" ; ", Editeurs);

    [System.Text.Json.Serialization.JsonIgnore]
    public string GenreAffichage => string.IsNullOrEmpty(CodeGenre) ? "" : $"{CodeGenre} – {Genre}";

    /// <summary>
    /// Livre pour la jeunesse : public visé jeunesse (codes a, b, c, d, e, j), ou rubrique 809
    /// « Littérature pour la jeunesse », ou genre/forme RAMEAU « Ouvrages pour la jeunesse ».
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EstJeunesse =>
        (CodePublic.Length > 0 && "abcdej".Contains(char.ToLowerInvariant(CodePublic[0])))
        || CodeGenre.Trim() == "809"
        || Bnf.FamillesGenre.EstJeunesse(FormesRameau);

    [System.Text.Json.Serialization.JsonIgnore]
    public string PublicAffichage => EstJeunesse ? "Jeunesse" : "Adulte";

    /// <summary>Genre dans la classification simplifiée en 12 genres (ou « Non classé »).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string FamilleGenre => Bnf.FamillesGenre.Famille(this);

    /// <summary>Rang du genre simplifié, pour trier la grille dans l'ordre des 12 genres.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int OrdreFamilleGenre => Bnf.FamillesGenre.Ordre(FamilleGenre);

    /// <summary>Genre affiché selon la classification choisie.</summary>
    public string GenreSelon(bool classification12Genres) => classification12Genres ? FamilleGenre : GenreAffichage;

    [System.Text.Json.Serialization.JsonIgnore]
    public string TitreComplet => string.IsNullOrEmpty(ComplementTitre) ? Titre : $"{Titre} : {ComplementTitre}";

    /// <summary>Lien vers la notice : catalogue BnF, ou Sudoc pour un livre découvert dans le Sudoc.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string UrlNotice =>
        OrigineEffective == Sources.Sudoc && RecordId.Length > 0 ? $"https://www.sudoc.fr/{RecordId}"
        : string.IsNullOrEmpty(Ark) ? "" : $"https://catalogue.bnf.fr/{Ark}";

    [System.Text.Json.Serialization.JsonIgnore]
    public string UrlCouverture => ACouverture && !string.IsNullOrEmpty(Ark)
        ? $"https://catalogue.bnf.fr/couverture?appName=NE&idArk={Ark}&couverture=1"
        : "";
}

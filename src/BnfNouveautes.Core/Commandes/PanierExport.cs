// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace BnfNouveautes.Core.Commandes;

/// <summary>
/// Export du panier en CSV lisible par Excel en français : séparateur « ; », virgule décimale,
/// encodage UTF-8 avec BOM (pour que les accents s'affichent correctement).
/// </summary>
public static class PanierExport
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <param name="classification12Genres">Colonne « Genre » : un des 12 genres simplifiés au lieu de la rubrique BnF.</param>
    public static string VersCsv(Panier panier, DateTime? date = null, bool classification12Genres = false)
    {
        var sb = new StringBuilder();
        void Ligne(params string?[] champs) => sb.Append(string.Join(";", champs.Select(Echapper))).Append("\r\n");
        string Montant(decimal? m) => m is { } v ? v.ToString("0.00", Fr) : "";

        var remise = panier.RemiseBibliotheques ? "9 %" : "";
        Ligne("EAN", "ISBN", "Titre", "Auteur(s)", "Éditeur", "Collection", "Genre", "Public", "Année", "Quantité",
              "Prix public TTC", "Prix unitaire HT", "Remise", "Total HT", "Source", "Bibliothèques Sudoc");
        foreach (var l in panier.Lignes)
        {
            var b = l.Livre;
            Ligne(b.Ean, b.Isbn, b.TitreComplet, b.AuteursAffichage, b.EditeursAffichage, b.Collection,
                  b.GenreSelon(classification12Genres), b.PublicAffichage, b.AnneePublication?.ToString(Fr), l.Quantite.ToString(Fr),
                  Montant(l.PrixTtc), Montant(l.PrixUnitaireHt), l.PrixTtc == null ? "" : remise, Montant(l.TotalHt),
                  b.SourcesAffichage, b.BibliothequesSudoc?.ToString(Fr));
        }

        sb.Append("\r\n");
        Ligne("Panier du", (date ?? DateTime.Now).ToString("dd/MM/yyyy HH:mm", Fr));
        Ligne("Titres", panier.Lignes.Count.ToString(Fr));
        Ligne("Exemplaires", panier.NombreExemplaires.ToString(Fr));
        if (panier.NombreSansPrix > 0)
            Ligne("Titres sans prix déclaré (non comptés)", panier.NombreSansPrix.ToString(Fr));
        if (panier.RemiseBibliotheques)
        {
            Ligne("Total HT avant remise", Montant(panier.TotalHtBrut));
            Ligne("Remise bibliothèques 9 %", Montant(-panier.MontantRemise));
        }
        Ligne("Total HT", Montant(panier.TotalHt));
        Ligne("TVA 5,5 %", Montant(panier.Tva));
        Ligne("Total TTC", Montant(panier.TotalTtc));
        return sb.ToString();
    }

    public static async Task EnregistrerCsvAsync(Panier panier, string chemin, bool classification12Genres = false)
    {
        await File.WriteAllTextAsync(chemin, VersCsv(panier, null, classification12Genres),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    /// <summary>Met le champ entre guillemets s'il contient un séparateur, un guillemet ou un saut de ligne.</summary>
    internal static string Echapper(string? champ)
    {
        champ ??= "";
        // Évite qu'Excel interprète un champ commençant par = + - @ comme une formule.
        if (champ.Length > 0 && "=+-@".Contains(champ[0]) && !decimal.TryParse(champ, NumberStyles.Number, Fr, out _))
            champ = "'" + champ;
        return champ.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + champ.Replace("\"", "\"\"") + "\"" : champ;
    }
}

/// <summary>Panier enregistré dans %LOCALAPPDATA%\BnfNouveautes\panier.json (retrouvé au prochain lancement).</summary>
public sealed class PanierStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Chemin { get; }

    public PanierStore(string? chemin = null)
    {
        Chemin = chemin ?? BnfNouveautes.Core.Storage.DossierDonnees.Fichier("panier.json");
    }

    public PanierEnregistre? Charger()
    {
        if (!File.Exists(Chemin)) return null;
        using var fs = File.OpenRead(Chemin);
        return JsonSerializer.Deserialize<PanierEnregistre>(fs, Options);
    }

    public void Enregistrer(PanierEnregistre panier)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Chemin)!);
        var temp = Chemin + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(panier, Options));
        File.Move(temp, Chemin, overwrite: true);
    }
}

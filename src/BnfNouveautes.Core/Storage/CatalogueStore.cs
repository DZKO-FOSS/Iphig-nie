// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Encodings.Web;
using System.Text.Json;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Storage;

/// <summary>Contenu du fichier local.</summary>
public sealed class CatalogueLocal
{
    public int Version { get; set; } = 1;

    /// <summary>Début de la dernière mise à jour réussie (complète ou incrémentale).</summary>
    public DateTime? DerniereMiseAJour { get; set; }

    /// <summary>Nombre de livres visibles visé lors de la construction du fichier (0 : ancien fichier).</summary>
    public int Objectif { get; set; }

    public string Source { get; set; } = "BnF – Bibliographie nationale française (API SRU)";
    public List<Book> Livres { get; set; } = new();
}

/// <summary>
/// Stockage local sans base SQL : un simple fichier JSON
/// (par défaut %LOCALAPPDATA%\BnfNouveautes\catalogue.json), écrit de façon atomique.
/// </summary>
public sealed class CatalogueStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false, // ~10 000 livres : fichier compact, chargé plus vite
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // garde les accents lisibles dans le fichier
    };

    public string Chemin { get; }

    public CatalogueStore(string? chemin = null)
    {
        Chemin = chemin ?? DossierDonnees.Fichier("catalogue.json");
    }

    public bool Existe => File.Exists(Chemin);

    public async Task<CatalogueLocal?> ChargerAsync(CancellationToken ct = default)
    {
        if (!File.Exists(Chemin)) return null;
        await using var fs = File.OpenRead(Chemin);
        return await JsonSerializer.DeserializeAsync<CatalogueLocal>(fs, Options, ct).ConfigureAwait(false);
    }

    public async Task EnregistrerAsync(CatalogueLocal catalogue, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Chemin)!);
        var temp = Chemin + ".tmp";
        await using (var fs = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(fs, catalogue, Options, ct).ConfigureAwait(false);
        }
        File.Move(temp, Chemin, overwrite: true);
    }
}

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

    /// <summary>
    /// Rechargement complet interrompu (application fermée, réseau coupé) : point de reprise.
    /// <see cref="Livres"/> contient alors les livres déjà reçus (et, plus anciens, ceux de la base précédente) ;
    /// le rechargement reprend là où il s'était arrêté, comme la découverte Sudoc.
    /// </summary>
    public EtatRechargement? RechargementEnCours { get; set; }
}

/// <summary>Avancement d'un rechargement complet BnF, enregistré après chaque fenêtre de dates.</summary>
public sealed class EtatRechargement
{
    /// <summary>Début du rechargement (les notices modifiées depuis sont relues à la fin d'une reprise).</summary>
    public DateTime Debut { get; set; }

    /// <summary>Fin (exclue) de la prochaine fenêtre à lire : les notices créées à partir de cette date sont déjà reçues.</summary>
    public DateTime ProchaineFin { get; set; }
}

/// <summary>
/// Stockage local sans base SQL : un simple fichier JSON
/// (par défaut %LOCALAPPDATA%\Iphigenie\catalogue.json), écrit de façon atomique.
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

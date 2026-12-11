// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;

namespace BnfNouveautes.Core.Storage;

/// <summary>Réglages de l'interface, retrouvés au prochain lancement.</summary>
public sealed class Preferences
{
    /// <summary>Affiche et filtre les genres selon la classification simplifiée en 12 genres.</summary>
    public bool Classification12Genres { get; set; }

    /// <summary>
    /// Utiliser le Sudoc et Google Books : livres absents de la BnF ajoutés à la liste, et notices complétées.
    /// Activé par défaut (aussi pour un ancien fichier sans ce réglage).
    /// </summary>
    public bool SourcesExternes { get; set; } = true;

    /// <summary>Adresse des web services Moccam (l'identifiant et le mot de passe sont dans le Gestionnaire d'identifiants Windows).</summary>
    public string AdresseMoccam { get; set; } = "";
}

/// <summary>Préférences enregistrées dans %LOCALAPPDATA%\BnfNouveautes\preferences.json.</summary>
public sealed class PreferencesStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string Chemin { get; }

    public PreferencesStore(string? chemin = null)
    {
        Chemin = chemin ?? DossierDonnees.Fichier("preferences.json");
    }

    /// <summary>Préférences enregistrées, ou valeurs par défaut si le fichier est absent ou illisible.</summary>
    public Preferences Charger()
    {
        try
        {
            if (!File.Exists(Chemin)) return new Preferences();
            return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Chemin), Options) ?? new Preferences();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Preferences();
        }
    }

    public void Enregistrer(Preferences preferences)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Chemin)!);
        var temp = Chemin + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(preferences, Options));
        File.Move(temp, Chemin, overwrite: true);
    }
}

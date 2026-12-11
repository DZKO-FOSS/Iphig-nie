// SPDX-License-Identifier: AGPL-3.0-or-later
namespace BnfNouveautes.Core.Storage;

/// <summary>
/// Dossier des données locales : %LOCALAPPDATA%\BnfNouveautes, sauf si la variable d'environnement
/// BNFNOUVEAUTES_DOSSIER indique un autre dossier (essais sur une copie des données).
/// Le nom d'origine du logiciel est gardé ici pour retrouver les données des postes déjà installés.
/// </summary>
public static class DossierDonnees
{
    public const string Variable = "BNFNOUVEAUTES_DOSSIER";

    public static string Chemin
    {
        get
        {
            var autre = Environment.GetEnvironmentVariable(Variable);
            return !string.IsNullOrWhiteSpace(autre)
                ? autre
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BnfNouveautes");
        }
    }

    public static string Fichier(params string[] parties) => Path.Combine(new[] { Chemin }.Concat(parties).ToArray());

    /// <summary>Ajoute une ligne au journal (journal.txt) ; ne lève jamais d'exception.</summary>
    public static void Journaliser(string message)
    {
        try
        {
            Directory.CreateDirectory(Chemin);
            File.AppendAllText(Fichier("journal.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch
        {
            // journal indisponible : sans conséquence
        }
    }
}

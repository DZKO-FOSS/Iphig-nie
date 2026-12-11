// SPDX-License-Identifier: AGPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace BnfNouveautes.Core.Storage;

/// <summary>Identifiant enregistré : nom d'utilisateur (peut être vide) et secret (clé d'API, mot de passe).</summary>
public sealed record Identifiant(string Utilisateur, string Secret)
{
    /// <summary>Le secret n'apparaît jamais dans un journal ni un message d'erreur.</summary>
    public override string ToString() => $"{Utilisateur} / {CoffreIdentifiants.Masquer(Secret)}";
}

/// <summary>
/// Secrets (clé Google Books, identifiants Moccam) enregistrés dans le Gestionnaire d'identifiants Windows
/// (Panneau de configuration › Gestionnaire d'identifiants › Informations d'identification Windows),
/// chiffrés par Windows pour la session de l'utilisateur. Rien n'est écrit dans les fichiers de l'application.
/// </summary>
public static class CoffreIdentifiants
{
    // Noms d'origine (avant le renommage en Iphigénie), gardés pour retrouver les identifiants déjà enregistrés.
    public const string CibleGoogle = "BnfNouveautes:GoogleBooks";
    public const string CibleMoccam = "BnfNouveautes:Moccam";

    private const int CredTypeGeneric = 1;
    private const int CredPersistLocalMachine = 2;
    private const int ErreurIntrouvable = 1168; // ERROR_NOT_FOUND

    [SupportedOSPlatform("windows")]
    public static void Ecrire(string cible, string utilisateur, string secret)
    {
        var blob = Encoding.Unicode.GetBytes(secret);
        if (blob.Length > 5 * 512) throw new ArgumentException("Secret trop long.", nameof(secret));
        var pBlob = Marshal.AllocHGlobal(Math.Max(1, blob.Length));
        try
        {
            Marshal.Copy(blob, 0, pBlob, blob.Length);
            var cred = new Credential
            {
                Type = CredTypeGeneric,
                TargetName = cible,
                UserName = utilisateur,
                CredentialBlobSize = blob.Length,
                CredentialBlob = pBlob,
                Persist = CredPersistLocalMachine,
                Comment = "Iphigénie",
            };
            if (!CredWrite(ref cred, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Enregistrement dans le Gestionnaire d'identifiants impossible.");
        }
        finally
        {
            Array.Clear(blob);
            Marshal.FreeHGlobal(pBlob);
        }
    }

    /// <summary>Identifiant enregistré, ou null s'il n'existe pas.</summary>
    [SupportedOSPlatform("windows")]
    public static Identifiant? Lire(string cible)
    {
        if (!CredRead(cible, CredTypeGeneric, 0, out var p))
        {
            var erreur = Marshal.GetLastWin32Error();
            if (erreur == ErreurIntrouvable) return null;
            throw new Win32Exception(erreur, "Lecture dans le Gestionnaire d'identifiants impossible.");
        }
        try
        {
            var cred = Marshal.PtrToStructure<Credential>(p);
            var secret = cred.CredentialBlobSize > 0 ? Marshal.PtrToStringUni(cred.CredentialBlob, cred.CredentialBlobSize / 2) : "";
            return new Identifiant(cred.UserName ?? "", secret);
        }
        finally
        {
            CredFree(p);
        }
    }

    /// <summary>Supprime l'identifiant ; faux s'il n'existait pas.</summary>
    [SupportedOSPlatform("windows")]
    public static bool Effacer(string cible)
    {
        if (CredDelete(cible, CredTypeGeneric, 0)) return true;
        var erreur = Marshal.GetLastWin32Error();
        if (erreur == ErreurIntrouvable) return false;
        throw new Win32Exception(erreur, "Suppression dans le Gestionnaire d'identifiants impossible.");
    }

    /// <summary>Lecture sans exception (coffre indisponible : comme absent).</summary>
    [SupportedOSPlatform("windows")]
    public static Identifiant? EssayerLire(string cible)
    {
        try { return Lire(cible); }
        catch (Win32Exception) { return null; }
    }

    /// <summary>Forme masquée d'un secret pour l'affichage : seuls les 4 derniers caractères d'une longue clé restent visibles.</summary>
    public static string Masquer(string? secret)
    {
        if (string.IsNullOrEmpty(secret)) return "";
        return secret.Length >= 16 ? new string('•', 8) + secret[^4..] : new string('•', 8);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll", SetLastError = false)]
    private static extern void CredFree(IntPtr buffer);
}

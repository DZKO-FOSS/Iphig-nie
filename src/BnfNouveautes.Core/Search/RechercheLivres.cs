// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Search;

/// <summary>Critères saisis dans l'interface. Les champs vides sont ignorés.</summary>
/// <param name="CodeGenre">Code BnF (ex. "803"), ou nom d'un des 12 genres si <paramref name="Classification12Genres"/>.</param>
/// <param name="Classification12Genres">Le filtre de genre porte sur les 12 genres simplifiés (<see cref="Bnf.FamillesGenre"/>).</param>
public sealed record CriteresRecherche(
    string? TexteLibre = null,
    string? Titre = null,
    string? Auteur = null,
    string? Editeur = null,
    string? CodeGenre = null,
    bool AfficherGuides = false,
    bool AfficherLanguesEtrangeres = false,
    bool Classification12Genres = false,
    PublicCible Public = PublicCible.Tous);

/// <summary>Filtre sur le public visé (voir <see cref="Book.EstJeunesse"/>).</summary>
public enum PublicCible
{
    Tous,
    Jeunesse,
    Adulte,
}

/// <summary>
/// Index en mémoire pour filtrer rapidement ~10 000 livres (quelques millisecondes par recherche).
/// Recherche insensible à la casse, aux accents et aux tirets des ISBN.
/// </summary>
public sealed class RechercheLivres
{
    private sealed record Entree(Book Livre, string Titre, string Auteurs, string Editeurs, string Tout);

    private readonly List<Entree> _entrees;

    public RechercheLivres(IEnumerable<Book> livres)
    {
        _entrees = livres.Select(l =>
        {
            var titre = Normaliser($"{l.Titre} {l.ComplementTitre}");
            var auteurs = Normaliser(string.Join(" | ", l.Auteurs.Concat(l.Contributeurs).Append(l.MentionResponsabilite)));
            var editeurs = Normaliser(string.Join(" | ", l.Editeurs));
            var tout = string.Join(" | ", titre, auteurs, editeurs,
                Normaliser(l.Collection), Normaliser(l.Genre), Normaliser(string.Join(" ", l.FormesRameau)),
                Normaliser(string.Join(" ", l.Sujets)), l.Isbn.Replace("-", ""), l.Ean);
            return new Entree(l, titre, auteurs, editeurs, tout);
        }).ToList();
    }

    public IEnumerable<Book> Filtrer(CriteresRecherche c)
    {
        var mots = Mots(c.TexteLibre);
        var titre = Normaliser(c.Titre);
        var auteur = Normaliser(c.Auteur);
        var editeur = Normaliser(c.Editeur);
        var genre = c.CodeGenre?.Trim();

        foreach (var e in _entrees)
        {
            if (!c.AfficherGuides && e.Livre.EstGuideTouristique) continue;
            if (!c.AfficherLanguesEtrangeres && !e.Livre.EstEnFrancais) continue;
            if (!CorrespondAuPublic(e.Livre, c.Public)) continue;
            if (titre.Length > 0 && !e.Titre.Contains(titre, StringComparison.Ordinal)) continue;
            if (auteur.Length > 0 && !e.Auteurs.Contains(auteur, StringComparison.Ordinal)) continue;
            if (editeur.Length > 0 && !e.Editeurs.Contains(editeur, StringComparison.Ordinal)) continue;
            if (!string.IsNullOrEmpty(genre) && !string.Equals(
                    c.Classification12Genres ? e.Livre.FamilleGenre : e.Livre.CodeGenre, genre, StringComparison.OrdinalIgnoreCase)) continue;
            if (mots.Count > 0 && !mots.All(m => e.Tout.Contains(m, StringComparison.Ordinal))) continue;
            yield return e.Livre;
        }
    }

    public static bool CorrespondAuPublic(Book livre, PublicCible p) => p switch
    {
        PublicCible.Jeunesse => livre.EstJeunesse,
        PublicCible.Adulte => !livre.EstJeunesse,
        _ => true,
    };

    /// <summary>Découpe la recherche libre en mots ; les ISBN saisis avec tirets sont compactés.</summary>
    private static List<string> Mots(string? texte)
    {
        var n = Normaliser(texte);
        return n.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(m => m.All(ch => char.IsDigit(ch) || ch == '-' || ch == 'x') && m.Any(char.IsDigit) ? m.Replace("-", "") : m)
                .ToList();
    }

    /// <summary>Minuscules, sans accents, apostrophes unifiées, espaces simples.</summary>
    public static string Normaliser(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        bool espace = false;
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = ch switch
            {
                '’' or '‘' or 'ʼ' or '`' => '\'',
                _ => char.ToLowerInvariant(ch),
            };
            if (ch == 'œ' || ch == 'Œ') { sb.Append("oe"); espace = false; continue; }
            if (ch == 'æ' || ch == 'Æ') { sb.Append("ae"); espace = false; continue; }
            if (char.IsWhiteSpace(c)) { if (!espace && sb.Length > 0) sb.Append(' '); espace = true; continue; }
            sb.Append(c);
            espace = false;
        }
        return sb.ToString().TrimEnd();
    }
}

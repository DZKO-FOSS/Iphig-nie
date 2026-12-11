// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Xml.Linq;
using BnfNouveautes.Core.Bnf;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Enrichissement;

/// <summary>Résultat de la lecture d'un fichier ISO 2709.</summary>
public sealed record LectureIso2709(List<Book> Livres, int NoticesLues, int NoticesIgnorees);

/// <summary>
/// Lecteur de notices UNIMARC au format d'échange ISO 2709 (fichiers .iso, .mrc, .pan, exports Moccam…).
/// Chaque notice est convertie en MARCXML puis lue par <see cref="UnimarcParser"/>, comme les notices BnF et Sudoc.
/// Encodages : UTF-8 (zone 100 $a positions 26-27 = « 50 », ou octets UTF-8 valides), ISO 5426 (« 03 »), sinon ISO-8859-1.
/// Les notices défectueuses sont ignorées et comptées.
/// </summary>
public static class Iso2709
{
    private const byte FinNotice = 0x1D, FinZone = 0x1E, DebutSousZone = 0x1F;

    public static LectureIso2709 Lire(byte[] octets, string origine)
    {
        var livres = new List<Book>();
        int lues = 0, ignorees = 0;
        int pos = 0;
        while (pos < octets.Length)
        {
            // Sauts de ligne ou espaces éventuels entre les notices.
            while (pos < octets.Length && (octets[pos] is (byte)'\r' or (byte)'\n' or (byte)' ' or 0)) pos++;
            if (pos >= octets.Length) break;
            int fin = Array.IndexOf(octets, FinNotice, pos);
            if (fin < 0) fin = octets.Length - 1;
            lues++;
            try
            {
                var xml = VersMarcXml(octets.AsSpan(pos, fin - pos + 1));
                var livre = UnimarcParser.ParseRecordQuelconque(xml);
                livre.Origine = origine;
                if (livre.Titre.Length == 0 && livre.Ean.Length == 0) ignorees++;
                else livres.Add(livre);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or IndexOutOfRangeException or DecoderFallbackException)
            {
                ignorees++;
            }
            pos = fin + 1;
        }
        return new LectureIso2709(livres, lues, ignorees);
    }

    /// <summary>Convertit une notice ISO 2709 en élément MARCXML (sans espace de noms).</summary>
    public static XElement VersMarcXml(ReadOnlySpan<byte> notice)
    {
        if (notice.Length < 26) throw new FormatException("Notice ISO 2709 trop courte.");
        var guide = Encoding.ASCII.GetString(notice[..24]);
        if (!int.TryParse(guide.AsSpan(12, 5), out var baseDonnees) || baseDonnees < 25 || baseDonnees > notice.Length)
            throw new FormatException("Adresse de base des données invalide.");

        var zones = new List<(string Tag, byte[] Octets)>();
        for (int i = 24; i + 12 <= baseDonnees - 1 && notice[i] != FinZone; i += 12)
        {
            var entree = Encoding.ASCII.GetString(notice.Slice(i, 12));
            var tag = entree[..3];
            if (!int.TryParse(entree.AsSpan(3, 4), out var longueur) || !int.TryParse(entree.AsSpan(7, 5), out var debut))
                throw new FormatException("Répertoire illisible.");
            int a = baseDonnees + debut;
            if (a + longueur > notice.Length) throw new FormatException("Zone hors de la notice.");
            var octetsZone = notice.Slice(a, longueur).ToArray();
            if (octetsZone.Length > 0 && octetsZone[^1] == FinZone) octetsZone = octetsZone[..^1];
            zones.Add((tag, octetsZone));
        }

        var decodeur = ChoisirEncodage(zones);
        var record = new XElement("record", new XElement("leader", guide));
        foreach (var (tag, octets) in zones)
        {
            if (string.CompareOrdinal(tag, "010") < 0)
            {
                record.Add(new XElement("controlfield", new XAttribute("tag", tag), Nettoyer(decodeur(octets))));
                continue;
            }
            var df = new XElement("datafield", new XAttribute("tag", tag),
                new XAttribute("ind1", octets.Length > 0 ? (char)octets[0] : ' '),
                new XAttribute("ind2", octets.Length > 1 ? (char)octets[1] : ' '));
            int p = Math.Min(2, octets.Length);
            while (p < octets.Length)
            {
                if (octets[p] != DebutSousZone) { p++; continue; }
                int suivant = Array.IndexOf(octets, DebutSousZone, p + 1);
                if (suivant < 0) suivant = octets.Length;
                if (p + 1 < suivant)
                {
                    var code = ((char)octets[p + 1]).ToString();
                    var valeur = decodeur(octets[(p + 2)..suivant]);
                    df.Add(new XElement("subfield", new XAttribute("code", code), Nettoyer(valeur)));
                }
                p = suivant;
            }
            record.Add(df);
        }
        return record;
    }

    /// <summary>Retire les caractères interdits en XML (caractères de contrôle).</summary>
    private static string Nettoyer(string s) =>
        new(s.Where(c => c is '\t' or '\n' or '\r' || c >= ' ' && c != '￾' && c != '￿').ToArray());

    private static Func<byte[], string> ChoisirEncodage(List<(string Tag, byte[] Octets)> zones)
    {
        // Zone 100 $a, positions 26-27 : jeu de caractères (« 50 » = Unicode, « 03 » = ISO 5426, « 01 » = ISO 646).
        var z100 = zones.FirstOrDefault(z => z.Tag == "100").Octets;
        string jeu = "";
        if (z100 != null)
        {
            int a = Array.IndexOf(z100, DebutSousZone);
            if (a >= 0 && a + 2 + 28 <= z100.Length) jeu = Encoding.ASCII.GetString(z100, a + 2 + 26, 2);
        }
        if (jeu == "50") return o => Encoding.UTF8.GetString(o);
        if (jeu == "03") return DecoderIso5426;
        var utf8Strict = new UTF8Encoding(false, true);
        bool toutUtf8 = zones.All(z =>
        {
            try { utf8Strict.GetString(z.Octets); return true; }
            catch (DecoderFallbackException) { return false; }
        });
        return toutUtf8 ? o => Encoding.UTF8.GetString(o) : o => Encoding.Latin1.GetString(o);
    }

    /// <summary>
    /// ISO 5426 (jeu des bibliothèques) : les diacritiques précèdent la lettre ; les octets ASCII sont inchangés.
    /// Couvre les accents usuels du français et des langues voisines ; les autres signes sont remplacés par « ? ».
    /// </summary>
    public static string DecoderIso5426(byte[] octets)
    {
        var sb = new StringBuilder(octets.Length);
        var diacritiques = new StringBuilder();
        foreach (var b in octets)
        {
            if (b < 0x80) { sb.Append((char)b).Append(diacritiques); diacritiques.Clear(); continue; }
            var combinant = b switch
            {
                0xC1 => '̀', // grave
                0xC2 => '́', // aigu
                0xC3 => '̂', // circonflexe
                0xC4 => '̃', // tilde
                0xC5 => '̄', // macron
                0xC6 => '̆', // brève
                0xC7 => '̇', // point suscrit
                0xC8 or 0xC9 => '̈', // tréma
                0xCA => '̊', // rond
                0xCD => '̋', // double aigu
                0xCF => '̌', // caron
                0xD0 => '̧', // cédille
                0xD3 => '̨', // ogonek
                _ => '\0',
            };
            if (combinant != '\0') { diacritiques.Append(combinant); continue; }
            sb.Append(b switch
            {
                0xE1 => 'Æ', 0xE2 => 'Đ', 0xE8 => 'Ł', 0xE9 => 'Ø', 0xEA => 'Œ', 0xF1 => 'æ', 0xF2 => 'đ', 0xF8 => 'ł',
                0xF9 => 'ø', 0xFA => 'œ', 0xFB => 'ß', 0xA9 => '\'', 0xB9 => '\'', 0xAB => '«', 0xBB => '»', 0xA3 => '£',
                0xA4 => '$', 0xA5 => '¥', 0xA7 => '§', 0xB0 => '°',
                _ => '?',
            });
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Écrit des notices MARCXML au format ISO 2709 en UTF-8 (utilisé pour les tests et les échanges).</summary>
    public static byte[] Ecrire(IEnumerable<XElement> notices)
    {
        using var ms = new MemoryStream();
        foreach (var record in notices)
        {
            var corps = new MemoryStream();
            var repertoire = new StringBuilder();
            foreach (var champ in record.Elements())
            {
                var nom = champ.Name.LocalName;
                if (nom == "leader") continue;
                var tag = (string?)champ.Attribute("tag") ?? "";
                byte[] octets;
                if (nom == "controlfield") octets = Encoding.UTF8.GetBytes(champ.Value);
                else
                {
                    var b = new List<byte>();
                    b.AddRange(Encoding.ASCII.GetBytes(((string?)champ.Attribute("ind1") ?? " ") + ((string?)champ.Attribute("ind2") ?? " ")));
                    foreach (var sz in champ.Elements())
                    {
                        b.Add(DebutSousZone);
                        b.AddRange(Encoding.ASCII.GetBytes((string?)sz.Attribute("code") ?? "a"));
                        b.AddRange(Encoding.UTF8.GetBytes(sz.Value));
                    }
                    octets = b.ToArray();
                }
                repertoire.Append(tag.PadLeft(3, '0')).Append((octets.Length + 1).ToString("D4")).Append(corps.Length.ToString("D5"));
                corps.Write(octets);
                corps.WriteByte(FinZone);
            }
            var rep = Encoding.ASCII.GetBytes(repertoire.Append((char)FinZone).ToString());
            int baseDonnees = 24 + rep.Length;
            int longueur = baseDonnees + (int)corps.Length + 1;
            var guide = $"{longueur:D5}nam0 22{baseDonnees:D5}   450 ";
            ms.Write(Encoding.ASCII.GetBytes(guide));
            ms.Write(rep);
            ms.Write(corps.ToArray());
            ms.WriteByte(FinNotice);
        }
        return ms.ToArray();
    }
}

// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Bnf;

/// <summary>Résultat d'une page de réponse SRU.</summary>
public sealed record SruPage(int NombreTotal, IReadOnlyList<Book> Livres, int? PositionSuivante);

/// <summary>
/// Lit les réponses SRU de catalogue.bnf.fr au format unimarcXchange (marcxchange v2)
/// et les convertit en <see cref="Book"/>.
/// </summary>
public static class UnimarcParser
{
    private static readonly XNamespace Srw = "http://www.loc.gov/zing/srw/";
    private static readonly XNamespace Mxc = "info:lc/xmlns/marcxchange-v2";
    private static readonly XNamespace Ixm = "http://catalogue.bnf.fr/namespaces/InterXMarc";

    /// <summary>Codes de fonction UNIMARC les plus fréquents dans les notices BnF.</summary>
    private static readonly Dictionary<string, string> Roles = new()
    {
        ["010"] = "adaptateur",
        ["020"] = "annotateur",
        ["070"] = "auteur",
        ["072"] = "auteur de l'argument",
        ["075"] = "postfacier",
        ["080"] = "préfacier",
        ["100"] = "auteur adapté",
        ["180"] = "cartographe",
        ["205"] = "collaborateur",
        ["212"] = "commentateur",
        ["220"] = "compilateur",
        ["340"] = "éditeur scientifique",
        ["365"] = "expert",
        ["440"] = "illustrateur",
        ["570"] = "autre",
        ["600"] = "photographe",
        ["651"] = "directeur de publication",
        ["673"] = "directeur de la recherche",
        ["710"] = "rédacteur",
        ["730"] = "traducteur",
    };

    public static SruPage ParseResponse(string xml)
    {
        var settings = new XmlReaderSettings
        {
            CheckCharacters = false,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var doc = XDocument.Load(reader);
        var root = doc.Root ?? throw new BnfApiException("Réponse SRU vide.");

        // Seul un diagnostic global fait échouer la page. Une notice illisible côté BnF arrive avec son propre
        // diagnostic dans son <recordData> (« erreur de traitement ») : elle est simplement ignorée.
        var diag = root.Elements().Where(e => e.Name.LocalName == "diagnostics")
                       .Elements().FirstOrDefault(e => e.Name.LocalName == "diagnostic");
        if (diag != null)
        {
            var msg = diag.Elements().FirstOrDefault(e => e.Name.LocalName == "message")?.Value;
            throw new BnfApiException($"La BnF a renvoyé une erreur : {msg ?? diag.Value}");
        }

        int total = int.TryParse(root.Element(Srw + "numberOfRecords")?.Value, out var n) ? n : 0;
        int? next = int.TryParse(root.Element(Srw + "nextRecordPosition")?.Value, out var p) ? p : null;

        var livres = new List<Book>();
        foreach (var rec in root.Descendants(Srw + "record"))
        {
            var marc = rec.Element(Srw + "recordData")?.Element(Mxc + "record");
            if (marc == null) continue;
            var book = ParseRecord(marc);

            var creation = rec.Element(Srw + "extraRecordData")?
                .Elements(Ixm + "attr")
                .FirstOrDefault(a => (string?)a.Attribute("name") == "CreationDate")?.Value;
            book.DateNotice = ParseYmd(creation) ?? book.DateNotice;
            livres.Add(book);
        }
        return new SruPage(total, livres, next);
    }

    /// <summary>
    /// Lit une notice UNIMARC en MARCXML quel que soit son espace de noms (Sudoc : aucun ; SRU Sudoc : MARC21 slim).
    /// </summary>
    public static Book ParseRecordQuelconque(XElement record)
    {
        static XElement Convertir(XElement e) => new(Mxc + e.Name.LocalName, e.Attributes().Where(a => !a.IsNamespaceDeclaration),
            e.Nodes().Select(n => n is XElement c ? Convertir(c) : n));
        return ParseRecord(Convertir(record));
    }

    /// <summary>Valeurs des sous-zones <paramref name="code"/> de toutes les zones <paramref name="tag"/> (espace de noms ignoré).</summary>
    public static IEnumerable<string> SousZones(XElement record, string tag, string code) =>
        record.Elements().Where(f => f.Name.LocalName == "datafield" && (string?)f.Attribute("tag") == tag)
              .SelectMany(f => f.Elements().Where(s => s.Name.LocalName == "subfield" && (string?)s.Attribute("code") == code))
              .Select(s => Clean(s.Value));

    public static Book ParseRecord(XElement marc)
    {
        var fields = marc.Elements(Mxc + "datafield")
            .Select(f => new Field((string?)f.Attribute("tag") ?? "", (string?)f.Attribute("ind2") ?? " ",
                f.Elements(Mxc + "subfield")
                 .Select(s => new Subfield((string?)s.Attribute("code") ?? "", Clean(s.Value)))
                 .ToList()))
            .ToList();
        var controls = marc.Elements(Mxc + "controlfield")
            .ToDictionary(c => (string?)c.Attribute("tag") ?? "", c => c.Value.Trim(), StringComparer.Ordinal);

        var b = new Book
        {
            Ark = ((string?)marc.Attribute("id") ?? "").Trim(),
            RecordId = controls.GetValueOrDefault("001", ""),
        };

        // 010 : ISBN, reliure, prix
        var f010 = First(fields, "010");
        if (f010 != null)
        {
            b.Isbn = f010.Get("a");
            b.Reliure = f010.Get("b");
            b.PrixDeclare = f010.Get("d");
            b.PrixEuros = ParsePrixEuros(b.PrixDeclare);
        }
        b.Ean = First(fields, "073")?.Get("a") ?? "";
        if (string.IsNullOrEmpty(b.Ean)) b.Ean = b.Isbn.Replace("-", "");

        // 100 : données générales, zone à positions fixes (9-12 = date de publication) : lue brute,
        // car Clean() réduirait les suites d'espaces et décalerait les positions.
        var f100 = marc.Elements(Mxc + "datafield").FirstOrDefault(f => (string?)f.Attribute("tag") == "100")?
            .Elements(Mxc + "subfield").FirstOrDefault(s => (string?)s.Attribute("code") == "a")?.Value ?? "";
        if (f100.Length >= 13 && int.TryParse(f100.AsSpan(9, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var annee) && annee > 1000)
            b.AnneePublication = annee;
        b.DateNotice = ParseYmd(f100.Length >= 8 ? f100[..8] : null);
        // Positions 17-19 : public visé ("a" jeunesse, "m" adulte grand public, "k" adulte spécialisé…)
        if (f100.Length >= 18) b.CodePublic = f100.Substring(17, Math.Min(3, f100.Length - 17)).Trim();

        b.Langue = string.Join(", ", All(fields, "101").SelectMany(f => f.GetAll("a")).Distinct());

        // 200 : titre et mention de responsabilité
        var f200 = First(fields, "200");
        if (f200 != null)
        {
            b.Titre = string.Join(" ; ", f200.GetAll("a"));
            var complement = f200.GetAll("e").ToList();
            var partie = f200.GetAll("h").Concat(f200.GetAll("i")).ToList();
            if (partie.Count > 0) b.Titre = $"{b.Titre}. {string.Join(". ", partie)}";
            b.ComplementTitre = string.Join(" : ", complement);
            b.MentionResponsabilite = string.Join(" ; ", f200.GetAll("f").Concat(f200.GetAll("g")));
        }

        b.Edition = First(fields, "205")?.Get("a") ?? "";

        // 210 / 214 : publication. 214 ind2=0 = publication, 1 = production (imprimeur), ...
        var pub = All(fields, "210").Concat(All(fields, "214").Where(f => f.Ind2 is "0" or " ")).ToList();
        foreach (var f in pub)
        {
            foreach (var ed in f.GetAll("c"))
            {
                var nom = ed.Trim('[', ']', ' ');
                if (nom.Length == 0 || nom.Equals("BNFAE", StringComparison.OrdinalIgnoreCase)) continue;
                if (!b.Editeurs.Contains(nom, StringComparer.OrdinalIgnoreCase)) b.Editeurs.Add(nom);
            }
            if (b.LieuPublication.Length == 0) b.LieuPublication = f.Get("a");
            if (b.DatePublication.Length == 0) b.DatePublication = f.Get("d");
        }
        if (b.AnneePublication == null)
        {
            var m = Regex.Match(b.DatePublication, @"\d{4}");
            if (m.Success) b.AnneePublication = int.Parse(m.Value, CultureInfo.InvariantCulture);
        }

        var f215 = First(fields, "215");
        if (f215 != null)
            b.Description = string.Join(", ", new[] { f215.Get("a"), f215.Get("c"), f215.Get("d") }.Where(s => s.Length > 0));

        // 225 (collection telle que sur le livre), sinon 410 (lien vers la collection)
        var f225 = First(fields, "225");
        if (f225 != null)
        {
            var coll = string.Join(". ", f225.GetAll("a").Concat(f225.GetAll("i")));
            var num = f225.Get("v");
            b.Collection = num.Length > 0 ? $"{coll} ; {num}" : coll;
        }
        else if (First(fields, "410") is { } f410)
        {
            var num = f410.Get("v");
            b.Collection = num.Length > 0 ? $"{f410.Get("t")} ; {num}" : f410.Get("t");
        }

        b.Resume = string.Join("\n", All(fields, "330").Select(f => f.Get("a")).Where(s => s.Length > 0));

        // Sujets RAMEAU (600-607) et genre/forme (608)
        foreach (var f in fields.Where(f => f.Tag is "600" or "601" or "602" or "604" or "605" or "606" or "607"))
        {
            var tete = f.Tag == "600" ? NomPersonne(f) : f.Get("a");
            var subdiv = f.Subfields.Where(s => s.Code is "x" or "y" or "z").Select(s => s.Value);
            var sujet = string.Join(" -- ", new[] { tete }.Concat(subdiv).Where(s => s.Length > 0));
            if (sujet.Length > 0 && !b.Sujets.Contains(sujet)) b.Sujets.Add(sujet);
        }
        b.FormesRameau = All(fields, "608").Select(f => f.Get("a")).Where(s => s.Length > 0).Distinct().ToList();

        b.Dewey = First(fields, "676")?.Get("a") ?? "";

        // 686 : cadre de classement de la Bibliographie nationale française
        var f686 = All(fields, "686").FirstOrDefault(f => f.Get("2").Contains("Bibliographie nationale", StringComparison.OrdinalIgnoreCase))
                   ?? First(fields, "686");
        if (f686 != null)
        {
            b.CodeGenre = f686.Get("a");
            b.Genre = CadreClassement.Libelle(b.CodeGenre);
        }

        // 700/701 : auteurs personnes ; 710/711 : collectivités auteurs ; 702/712 : autres responsabilités
        foreach (var f in fields.Where(f => f.Tag is "700" or "701" or "710" or "711" or "702" or "712"))
        {
            var nom = f.Tag.StartsWith("71") ? Collectivite(f) : NomPersonne(f);
            if (nom.Length == 0) continue;
            var codeRole = f.Get("4");
            bool principal = f.Tag is "700" or "701" or "710" or "711";
            if (principal && (codeRole.Length == 0 || codeRole == "070"))
            {
                if (!b.Auteurs.Contains(nom)) b.Auteurs.Add(nom);
            }
            else
            {
                var role = Roles.TryGetValue(codeRole, out var r) ? r : (codeRole.Length > 0 ? $"fonction {codeRole}" : "contributeur");
                var entree = $"{nom} ({role})";
                if (!b.Contributeurs.Contains(entree)) b.Contributeurs.Add(entree);
            }
        }

        b.ACouverture = All(fields, "856").Any(f => f.Get("b").Contains("couverture", StringComparison.OrdinalIgnoreCase));
        return b;
    }

    /// <summary>Convertit "8,90 EUR" ou "16 €" en 8.90 / 16. Renvoie null pour les autres devises.</summary>
    public static decimal? ParsePrixEuros(string? prix)
    {
        if (string.IsNullOrWhiteSpace(prix)) return null;
        var m = Regex.Match(prix, @"(\d[\d\s ]*(?:[.,]\d{1,2})?)\s*(EUR|€|euros?)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var nombre = Regex.Replace(m.Groups[1].Value, @"[\s ]", "").Replace(',', '.');
        return decimal.TryParse(nombre, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static string NomPersonne(Field f)
    {
        var nom = f.Get("a");
        var prenom = f.Get("b");
        return (prenom.Length > 0 ? $"{prenom} {nom}" : nom).Trim();
    }

    private static string Collectivite(Field f)
    {
        var parts = new[] { f.Get("a") }.Concat(f.GetAll("b")).Where(s => s.Length > 0);
        return string.Join(". ", parts).Trim();
    }

    private static DateTime? ParseYmd(string? s) =>
        s != null && DateTime.TryParseExact(s.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;

    /// <summary>
    /// Supprime les caractères de non-tri (NSB U+0088 / NSE U+0089) qui entourent les articles
    /// ("\u0088Le \u0089Petit futé" → "Le Petit futé") et normalise les espaces.
    /// </summary>
    public static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is '\u0088' or '\u0089' or '\u0098' or '\u009C') continue;
            sb.Append(char.IsControl(c) ? ' ' : c);
        }
        return Regex.Replace(sb.ToString(), @"\s{2,}", " ").Trim();
    }

    private static Field? First(List<Field> fields, string tag) => fields.FirstOrDefault(f => f.Tag == tag);
    private static IEnumerable<Field> All(List<Field> fields, string tag) => fields.Where(f => f.Tag == tag);

    private sealed record Subfield(string Code, string Value);

    private sealed record Field(string Tag, string Ind2, List<Subfield> Subfields)
    {
        public string Get(string code) => Subfields.FirstOrDefault(s => s.Code == code)?.Value ?? "";
        public IEnumerable<string> GetAll(string code) => Subfields.Where(s => s.Code == code).Select(s => s.Value).Where(v => v.Length > 0);
    }
}

public sealed class BnfApiException : Exception
{
    public BnfApiException(string message, Exception? inner = null) : base(message, inner) { }
}

// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace BnfNouveautes.Core.Commandes;

/// <summary>Couleurs des paniers : teinte au hasard, saturation 65 %, luminosité 45 % (texte blanc lisible).</summary>
public static class CouleursPanier
{
    /// <summary>Couleur du panier unique des premières versions.</summary>
    public const string Orange = "#E8590C";

    /// <summary>Écart minimal de teinte (en degrés) avec les paniers existants, tant que c'est possible.</summary>
    public const double EcartMinimal = 30;

    public const double Saturation = 0.65;
    public const double Luminosite = 0.45;

    /// <summary>Nouvelle couleur dont la teinte est à au moins 30° de celles des couleurs existantes (sinon la plus éloignée possible).</summary>
    public static string Choisir(IEnumerable<string> existantes, Random hasard)
    {
        var teintes = existantes.Select(Teinte).Where(t => t != null).Select(t => t!.Value).ToList();
        // Teintes candidates (au degré près) avec leur distance à la teinte existante la plus proche.
        var candidates = Enumerable.Range(0, 360)
            .Select(h => (Teinte: (double)h, Ecart: teintes.Count == 0 ? 180 : teintes.Min(t => Ecart(h, t))))
            .ToList();
        // Marge d'un degré : la conversion en #RRGGBB arrondit légèrement la teinte.
        var libres = candidates.Where(c => c.Ecart >= EcartMinimal + 1).ToList();
        if (libres.Count > 0) return DepuisTeinte(libres[hasard.Next(libres.Count)].Teinte);
        // Plus de place à 30° : la teinte la plus éloignée de toutes, départagée au hasard.
        var max = candidates.Max(c => c.Ecart);
        var meilleures = candidates.Where(c => c.Ecart >= max - 0.5).ToList();
        return DepuisTeinte(meilleures[hasard.Next(meilleures.Count)].Teinte);
    }

    /// <summary>Distance angulaire entre deux teintes (0 à 180).</summary>
    public static double Ecart(double a, double b)
    {
        var d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }

    /// <summary>"#RRGGBB" d'une teinte (0-360) avec la saturation et la luminosité des paniers.</summary>
    public static string DepuisTeinte(double teinte)
    {
        double c = (1 - Math.Abs(2 * Luminosite - 1)) * Saturation;
        double hp = (teinte % 360 + 360) % 360 / 60;
        double x = c * (1 - Math.Abs(hp % 2 - 1));
        (double r, double g, double b) = hp switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        double m = Luminosite - c / 2;
        int Octet(double v) => (int)Math.Round(Math.Clamp(v + m, 0, 1) * 255);
        return $"#{Octet(r):X2}{Octet(g):X2}{Octet(b):X2}";
    }

    /// <summary>Teinte (0-360) d'une couleur "#RRGGBB", ou null si illisible ou grise.</summary>
    public static double? Teinte(string? couleur)
    {
        if (couleur is not { Length: 7 } || couleur[0] != '#'
            || !int.TryParse(couleur.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return null;
        double r = (rgb >> 16 & 0xFF) / 255.0, g = (rgb >> 8 & 0xFF) / 255.0, b = (rgb & 0xFF) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d < 1e-9) return null;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60 + 360) % 360;
    }
}

/// <summary>
/// Les paniers de commande, dans l'ordre des onglets. Il y en a toujours au moins un ;
/// le premier reçoit les livres ajoutés par double-clic.
/// </summary>
public sealed class Paniers
{
    private readonly Random _hasard;

    public ObservableCollection<Panier> Liste { get; } = new();

    /// <summary>Levé à chaque modification d'un panier ou de la liste (ajout, suppression, ordre) : sert à enregistrer.</summary>
    public event EventHandler? Modifie;

    public Paniers(Random? hasard = null)
    {
        _hasard = hasard ?? new Random();
        Liste.CollectionChanged += ListeChangee;
        Creer();
    }

    /// <summary>Premier panier dans l'ordre des onglets.</summary>
    public Panier Premier => Liste[0];

    /// <summary>Nombre maximal de paniers que l'on peut créer.</summary>
    public const int Maximum = 12;

    /// <summary>Faux quand le maximum est atteint (un fichier qui en contient davantage est chargé en entier).</summary>
    public bool PeutCreer => Liste.Count < Maximum;

    /// <summary>
    /// Crée un panier « Panier N » (premier numéro libre), d'une couleur bien distincte des autres, placé en dernier.
    /// Renvoie null si le maximum de <see cref="Maximum"/> paniers est atteint.
    /// </summary>
    public Panier? Creer(string? nom = null)
    {
        if (!PeutCreer) return null;
        var panier = new Panier
        {
            Nom = string.IsNullOrWhiteSpace(nom) ? NomLibre() : nom,
            Couleur = CouleursPanier.Choisir(Liste.Select(p => p.Couleur), _hasard),
        };
        Liste.Add(panier);
        return panier;
    }

    public string NomLibre()
    {
        for (int n = 1; ; n++)
        {
            var nom = $"Panier {n}";
            if (!Liste.Any(p => string.Equals(p.Nom, nom, StringComparison.OrdinalIgnoreCase))) return nom;
        }
    }

    /// <summary>Renomme (un nom vide ou blanc garde l'ancien).</summary>
    public void Renommer(Panier panier, string? nom) => panier.Nom = nom ?? "";

    /// <summary>Nouvelle couleur au hasard, distincte des autres paniers.</summary>
    public void ChangerCouleur(Panier panier) =>
        panier.Couleur = CouleursPanier.Choisir(Liste.Where(p => p != panier).Select(p => p.Couleur).Append(panier.Couleur), _hasard);

    public bool PeutSupprimer => Liste.Count > 1;

    /// <summary>Supprime un panier ; refusé s'il est le seul.</summary>
    public bool Supprimer(Panier panier)
    {
        if (!PeutSupprimer) return false;
        return Liste.Remove(panier);
    }

    /// <summary>Place le panier à la position donnée (bornée à la liste).</summary>
    public void Deplacer(Panier panier, int position)
    {
        int ancienne = Liste.IndexOf(panier);
        if (ancienne < 0) return;
        position = Math.Clamp(position, 0, Liste.Count - 1);
        if (position != ancienne) Liste.Move(ancienne, position);
    }

    public void DeplacerAGauche(Panier panier) => Deplacer(panier, Liste.IndexOf(panier) - 1);
    public void DeplacerADroite(Panier panier) => Deplacer(panier, Liste.IndexOf(panier) + 1);

    /// <summary>Panier contenant cette ligne.</summary>
    public Panier? Contenant(LignePanier ligne) => Liste.FirstOrDefault(p => p.Lignes.Contains(ligne));

    // ---------- Enregistrement ----------

    public PaniersEnregistres VersEnregistrement() => new() { Paniers = Liste.Select(p => p.VersEnregistrement()).ToList() };

    /// <summary>Remplace les paniers par ceux enregistrés (au moins un panier est toujours créé).</summary>
    public void Charger(PaniersEnregistres donnees)
    {
        Liste.Clear();
        foreach (var d in donnees.Paniers.Where(p => p != null))
        {
            var panier = new Panier();
            panier.Charger(d);
            if (string.IsNullOrWhiteSpace(d.Nom)) panier.Nom = NomLibre();
            if (string.IsNullOrWhiteSpace(d.Couleur))
                panier.Couleur = CouleursPanier.Choisir(Liste.Select(p => p.Couleur), _hasard);
            Liste.Add(panier);
        }
        if (Liste.Count == 0) Creer();
    }

    private void ListeChangee(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
            foreach (Panier p in e.OldItems) p.Modifie -= PanierModifie;
        if (e.NewItems != null)
            foreach (Panier p in e.NewItems) p.Modifie += PanierModifie;
        Modifie?.Invoke(this, EventArgs.Empty);
    }

    private void PanierModifie(object? sender, EventArgs e) => Modifie?.Invoke(this, EventArgs.Empty);
}

/// <summary>Contenu du fichier paniers.json : les paniers dans l'ordre des onglets.</summary>
public sealed class PaniersEnregistres
{
    public int Version { get; set; } = 2;
    public List<PanierEnregistre> Paniers { get; set; } = new();
}

/// <summary>
/// Paniers enregistrés dans %LOCALAPPDATA%\BnfNouveautes\paniers.json. Si seul l'ancien panier.json existe,
/// il devient « Panier 1 » (l'ancien fichier est conservé tel quel, comme sauvegarde).
/// </summary>
public sealed class PaniersStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Chemin { get; }
    public string CheminAncien { get; }

    public PaniersStore(string? chemin = null, string? cheminAncien = null)
    {
        var dossier = BnfNouveautes.Core.Storage.DossierDonnees.Chemin;
        Chemin = chemin ?? Path.Combine(dossier, "paniers.json");
        CheminAncien = cheminAncien ?? Path.Combine(Path.GetDirectoryName(Chemin) ?? dossier, "panier.json");
    }

    public PaniersEnregistres? Charger()
    {
        if (File.Exists(Chemin))
        {
            using var fs = File.OpenRead(Chemin);
            return JsonSerializer.Deserialize<PaniersEnregistres>(fs, Options);
        }
        if (File.Exists(CheminAncien))
        {
            PanierEnregistre? ancien;
            using (var fs = File.OpenRead(CheminAncien))
                ancien = JsonSerializer.Deserialize<PanierEnregistre>(fs, Options);
            if (ancien == null) return null;
            if (string.IsNullOrWhiteSpace(ancien.Nom)) ancien.Nom = "Panier 1";
            if (string.IsNullOrWhiteSpace(ancien.Couleur)) ancien.Couleur = CouleursPanier.Orange;
            return new PaniersEnregistres { Paniers = { ancien } };
        }
        return null;
    }

    public void Enregistrer(PaniersEnregistres paniers)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Chemin)!);
        var temp = Chemin + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(paniers, Options));
        File.Move(temp, Chemin, overwrite: true);
    }
}

// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Core.Commandes;

/// <summary>Calculs de prix d'un livre : le prix déclaré au dépôt légal est le prix public TTC (TVA à 5,5 %).</summary>
public static class Tarifs
{
    /// <summary>TVA sur les livres en France.</summary>
    public const decimal TauxTva = 0.055m;

    /// <summary>Remise maximale accordée aux bibliothèques (loi du 18 juin 2003).</summary>
    public const decimal TauxRemiseBibliotheques = 0.09m;

    public static decimal Arrondir(decimal montant) => Math.Round(montant, 2, MidpointRounding.AwayFromZero);

    /// <summary>Prix unitaire hors taxes, arrondi au centime.</summary>
    public static decimal Ht(decimal prixTtc) => Arrondir(prixTtc / (1 + TauxTva));
}

/// <summary>Un livre du panier et sa quantité.</summary>
public sealed class LignePanier : INotifyPropertyChanged
{
    public Book Livre { get; set; } = new();

    private int _quantite = 1;
    public int Quantite
    {
        get => _quantite;
        set
        {
            var v = Math.Clamp(value, 1, 999);
            if (v == _quantite) return;
            _quantite = v;
            Notifier();
            NotifierMontants();
        }
    }

    private decimal _tauxRemise;
    /// <summary>Taux de remise appliqué (fixé par le panier).</summary>
    [JsonIgnore]
    public decimal TauxRemise
    {
        get => _tauxRemise;
        internal set
        {
            if (value == _tauxRemise) return;
            _tauxRemise = value;
            Notifier();
            NotifierMontants();
        }
    }

    /// <summary>Prix public TTC déclaré au dépôt légal (null s'il n'est pas connu en euros).</summary>
    [JsonIgnore] public decimal? PrixTtc => Livre.PrixEuros;

    [JsonIgnore] public decimal? PrixUnitaireHt => PrixTtc is { } p ? Tarifs.Ht(p) : null;

    /// <summary>Total HT avant remise.</summary>
    [JsonIgnore] public decimal? TotalHtBrut => PrixUnitaireHt * Quantite;

    [JsonIgnore] public decimal? MontantRemise => TotalHtBrut is { } t ? Tarifs.Arrondir(t * TauxRemise) : null;

    /// <summary>Total HT après remise éventuelle.</summary>
    [JsonIgnore] public decimal? TotalHt => TotalHtBrut - MontantRemise;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Notifier([CallerMemberName] string? nom = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nom));

    private void NotifierMontants()
    {
        foreach (var p in new[] { nameof(TotalHtBrut), nameof(MontantRemise), nameof(TotalHt) }) Notifier(p);
    }
}

/// <summary>Panier de commande : livres choisis, quantités, remise bibliothèques et totaux.</summary>
public sealed class Panier : INotifyPropertyChanged
{
    public ObservableCollection<LignePanier> Lignes { get; } = new();

    /// <summary>Levé à chaque modification (ajout, retrait, quantité, remise) : sert à enregistrer le panier.</summary>
    public event EventHandler? Modifie;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Panier()
    {
        Lignes.CollectionChanged += LignesChangees;
    }

    /// <summary>Identifiant stable (ne change pas quand le panier est renommé).</summary>
    public string Id { get; private set; } = Guid.NewGuid().ToString("N");

    private string _nom = "Panier";
    /// <summary>Nom affiché dans l'onglet du panier.</summary>
    public string Nom
    {
        get => _nom;
        set
        {
            var v = (value ?? "").Trim();
            if (v.Length == 0 || v == _nom) return; // un nom vide garde l'ancien
            _nom = v;
            Notifier();
            Modifie?.Invoke(this, EventArgs.Empty);
        }
    }

    private string _couleur = CouleursPanier.Orange;
    /// <summary>Couleur du panier, "#RRGGBB".</summary>
    public string Couleur
    {
        get => _couleur;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == _couleur) return;
            _couleur = value;
            Notifier();
            Modifie?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool _remise;
    /// <summary>Applique la remise de 9 % accordée aux bibliothèques.</summary>
    public bool RemiseBibliotheques
    {
        get => _remise;
        set
        {
            if (value == _remise) return;
            _remise = value;
            foreach (var l in Lignes) l.TauxRemise = TauxRemise;
            Notifier();
            Recalculer();
        }
    }

    public decimal TauxRemise => RemiseBibliotheques ? Tarifs.TauxRemiseBibliotheques : 0m;

    // ---------- Totaux ----------

    /// <summary>Nombre d'exemplaires (somme des quantités).</summary>
    public int NombreExemplaires => Lignes.Sum(l => l.Quantite);

    /// <summary>Nombre de titres sans prix déclaré en euros (non comptés dans les totaux).</summary>
    public int NombreSansPrix => Lignes.Count(l => l.PrixTtc == null);

    public decimal TotalHtBrut => Lignes.Sum(l => l.TotalHtBrut ?? 0m);
    public decimal MontantRemise => Lignes.Sum(l => l.MontantRemise ?? 0m);
    public decimal TotalHt => TotalHtBrut - MontantRemise;
    public decimal Tva => Tarifs.Arrondir(TotalHt * Tarifs.TauxTva);
    public decimal TotalTtc => TotalHt + Tva;

    // ---------- Opérations ----------

    /// <summary>Clé d'identité d'un livre : ARK, sinon EAN/ISBN, sinon numéro de notice.</summary>
    public static string Cle(Book livre) =>
        !string.IsNullOrEmpty(livre.Ark) ? livre.Ark
        : !string.IsNullOrEmpty(livre.Ean) ? livre.Ean
        : !string.IsNullOrEmpty(livre.Isbn) ? livre.Isbn
        : livre.RecordId;

    public LignePanier? Trouver(Book livre)
    {
        var cle = Cle(livre);
        return Lignes.FirstOrDefault(l => ReferenceEquals(l.Livre, livre) || (cle.Length > 0 && Cle(l.Livre) == cle));
    }

    /// <summary>Ajoute un livre ; s'il est déjà dans le panier, augmente sa quantité de 1.</summary>
    /// <returns>La ligne concernée et vrai si elle vient d'être créée.</returns>
    public (LignePanier Ligne, bool Nouvelle) Ajouter(Book livre, int quantite = 1)
    {
        var existante = Trouver(livre);
        if (existante != null)
        {
            existante.Quantite += quantite;
            return (existante, false);
        }
        var ligne = new LignePanier { Livre = livre, Quantite = quantite };
        Lignes.Add(ligne);
        return (ligne, true);
    }

    public void Retirer(LignePanier ligne) => Lignes.Remove(ligne);

    public void Vider() => Lignes.Clear();

    public bool Contient(Book livre) => Trouver(livre) != null;

    // ---------- Enregistrement ----------

    public PanierEnregistre VersEnregistrement() => new()
    {
        Id = Id,
        Nom = Nom,
        Couleur = Couleur,
        RemiseBibliotheques = RemiseBibliotheques,
        Lignes = Lignes.Select(l => new LignePanierEnregistree { Livre = l.Livre, Quantite = l.Quantite }).ToList(),
    };

    public void Charger(PanierEnregistre donnees)
    {
        Lignes.Clear();
        if (!string.IsNullOrWhiteSpace(donnees.Id)) Id = donnees.Id;
        if (!string.IsNullOrWhiteSpace(donnees.Nom)) { _nom = donnees.Nom.Trim(); Notifier(nameof(Nom)); }
        if (!string.IsNullOrWhiteSpace(donnees.Couleur)) { _couleur = donnees.Couleur; Notifier(nameof(Couleur)); }
        _remise = donnees.RemiseBibliotheques;
        foreach (var l in donnees.Lignes.Where(l => l.Livre != null))
            Lignes.Add(new LignePanier { Livre = l.Livre, Quantite = l.Quantite });
        Notifier(nameof(RemiseBibliotheques));
        Recalculer();
    }

    // ---------- Notifications ----------

    private void LignesChangees(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
            foreach (LignePanier l in e.OldItems) l.PropertyChanged -= LigneChangee;
        if (e.NewItems != null)
            foreach (LignePanier l in e.NewItems)
            {
                l.TauxRemise = TauxRemise;
                l.PropertyChanged += LigneChangee;
            }
        // Clear() (Reset) ne fournit pas les anciennes lignes : leurs abonnements disparaissent avec elles.
        Recalculer();
    }

    private void LigneChangee(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LignePanier.Quantite)) Recalculer();
    }

    private void Recalculer()
    {
        foreach (var p in new[] { nameof(NombreExemplaires), nameof(NombreSansPrix), nameof(TotalHtBrut), nameof(MontantRemise),
                                  nameof(TotalHt), nameof(Tva), nameof(TotalTtc), nameof(TauxRemise) })
            Notifier(p);
        Modifie?.Invoke(this, EventArgs.Empty);
    }

    private void Notifier([CallerMemberName] string? nom = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nom));
}

/// <summary>Un panier enregistré (élément de paniers.json ; seul contenu de l'ancien panier.json).</summary>
public sealed class PanierEnregistre
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Nom { get; set; } = "";
    public string Couleur { get; set; } = "";
    public bool RemiseBibliotheques { get; set; }
    public List<LignePanierEnregistree> Lignes { get; set; } = new();
}

public sealed class LignePanierEnregistree
{
    /// <summary>Le livre complet est gardé : il reste dans le panier même s'il sort du catalogue local.</summary>
    public Book Livre { get; set; } = new();
    public int Quantite { get; set; } = 1;
}

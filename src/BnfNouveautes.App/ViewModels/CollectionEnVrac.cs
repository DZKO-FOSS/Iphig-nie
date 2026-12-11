// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace BnfNouveautes.App.ViewModels;

/// <summary>
/// ObservableCollection dont le contenu peut être remplacé d'un coup, avec une seule notification
/// (au lieu d'une par élément : indispensable pour ~10 000 livres). Le tri choisi dans la grille est conservé.
/// </summary>
public sealed class CollectionEnVrac<T> : ObservableCollection<T>
{
    public void Remplacer(IEnumerable<T> elements)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var e in elements) Items.Add(e);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}

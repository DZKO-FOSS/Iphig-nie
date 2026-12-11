// SPDX-License-Identifier: AGPL-3.0-or-later
namespace BnfNouveautes.Core.Enrichissement;

/// <summary>Source momentanément indisponible (quota, 429, 503…) : réessayer après <see cref="ReessayerApres"/>.</summary>
public sealed class SourceIndisponibleException : Exception
{
    public DateTime ReessayerApres { get; }
    public SourceIndisponibleException(string message, DateTime reessayerApres) : base(message) => ReessayerApres = reessayerApres;
}

/// <summary>
/// Débit maximal vers un service (ex. 3 requêtes par seconde), et pause après un refus (429) :
/// tant que la pause court, les appels échouent aussitôt avec <see cref="SourceIndisponibleException"/>.
/// </summary>
public sealed class Limiteur
{
    private readonly TimeSpan _intervalle;
    private readonly SemaphoreSlim _verrou = new(1, 1);
    private DateTime _prochain = DateTime.MinValue;
    private int _refusSuccessifs;

    public string Nom { get; }
    public Func<DateTime> Maintenant { get; init; } = () => DateTime.Now;

    /// <summary>Fin de la pause en cours (null s'il n'y en a pas).</summary>
    public DateTime? PauseJusqua { get; private set; }

    public Limiteur(string nom, double requetesParSeconde)
    {
        Nom = nom;
        _intervalle = TimeSpan.FromSeconds(1 / requetesParSeconde);
    }

    public bool EnPause => PauseJusqua is { } p && p > Maintenant();

    /// <summary>Attend son tour (sans dépasser le débit). Échoue aussitôt si le service est en pause.</summary>
    public async Task AttendreAsync(CancellationToken ct)
    {
        VerifierPause();
        await _verrou.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var attente = _prochain - DateTime.UtcNow;
            if (attente > TimeSpan.Zero) await Task.Delay(attente, ct).ConfigureAwait(false);
            _prochain = DateTime.UtcNow + _intervalle;
        }
        finally
        {
            _verrou.Release();
        }
        VerifierPause();
    }

    private void VerifierPause()
    {
        if (EnPause) throw new SourceIndisponibleException($"{Nom} : en pause jusqu'à {PauseJusqua:HH:mm}.", PauseJusqua!.Value);
    }

    /// <summary>Refus du service : pause de 30 s, 1 min, 2 min… (maximum 30 min), ou jusqu'à la date donnée.</summary>
    public SourceIndisponibleException Refus(string message, DateTime? jusqua = null)
    {
        _refusSuccessifs++;
        var fin = jusqua ?? Maintenant().AddSeconds(Math.Min(1800, 30 * Math.Pow(2, _refusSuccessifs - 1)));
        PauseJusqua = fin;
        return new SourceIndisponibleException($"{Nom} : {message}", fin);
    }

    public void Succes() => _refusSuccessifs = 0;

    /// <summary>Lève la pause (par exemple quand une clé d'API est ajoutée : le quota anonyme ne s'applique plus).</summary>
    public void Reprendre()
    {
        PauseJusqua = null;
        _refusSuccessifs = 0;
    }
}

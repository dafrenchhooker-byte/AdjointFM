namespace AdjointFM.Core.Adjoint;

/// <summary>
/// Petit générateur aléatoire déterministe (SplitMix64), identique sur toutes
/// les versions de .NET / Mono : un même match donne toujours les mêmes tirages.
/// </summary>
public sealed class GenerateurDeterministe
{
    private ulong _etat;

    public GenerateurDeterministe(ulong graine) => _etat = graine;

    public ulong SuivantBrut()
    {
        ulong z = _etat += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Nombre dans [0, 1).</summary>
    public double Suivant() => (SuivantBrut() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Entier dans [min, max] (bornes incluses).</summary>
    public int Entier(int min, int max) => min + (int)(Suivant() * (max - min + 1));

    /// <summary>
    /// Graine stable à partir de textes (id du match, id du constat…).
    /// N'utilise pas string.GetHashCode(), qui change à chaque lancement en .NET moderne.
    /// </summary>
    public static ulong Graine(params string[] parties)
    {
        ulong h = 14695981039346656037UL; // FNV-1a 64 bits
        foreach (var partie in parties)
        {
            foreach (char c in partie)
            {
                h ^= c;
                h *= 1099511628211UL;
            }
            h ^= 0x1F; // séparateur entre les parties
            h *= 1099511628211UL;
        }
        return h;
    }
}

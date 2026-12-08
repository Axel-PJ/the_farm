namespace Farm.Sim.WorldGen;

public static class SeedHash
{
    public static ulong Mix(ulong z)
    {
        unchecked
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    public static ulong Hash(ulong seed, ulong salt, ulong index = 0)
    {
        unchecked
        {
            return Mix(Mix(Mix(seed) ^ salt) ^ index);
        }
    }

    public static int Range(ulong seed, ulong salt, ulong index, int min, int maxExclusive)
    {
        if (maxExclusive <= min) throw new ArgumentOutOfRangeException(nameof(maxExclusive));
        unchecked
        {
            return min + (int)(Hash(seed, salt, index) % (ulong)(maxExclusive - min));
        }
    }
}

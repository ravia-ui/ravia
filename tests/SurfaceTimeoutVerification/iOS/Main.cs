namespace Ravia.Verification.Timeout;

internal static class Program
{
    private static void Main(string[] args)
    {
#if EMBEDDED
        UIApplication.Main(args, null, typeof(EmbeddedDelegate));
#else
        UIApplication.Main(args, null, typeof(WindowDelegate));
#endif
    }
}

namespace SoundBaton;

/// <summary>Time and background work for the switching code. The tests swap this file for a clock of
/// their own, so hours of use run in a moment.</summary>
internal static class Clock
{
    public static DateTime UtcNow => DateTime.UtcNow;
    public static void Sleep(int ms) => Thread.Sleep(ms);
    public static void Run(Action work) => ThreadPool.QueueUserWorkItem(_ => work());
    public static void After(int ms, Action work) => Task.Delay(ms).ContinueWith(_ => work());
    public static IDisposable Every(int firstMs, int ms, Action work) => new System.Threading.Timer(_ => work(), null, firstMs, ms);
}

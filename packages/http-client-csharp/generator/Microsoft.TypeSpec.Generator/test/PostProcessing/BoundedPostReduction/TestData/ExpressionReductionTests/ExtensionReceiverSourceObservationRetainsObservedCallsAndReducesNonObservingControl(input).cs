using System.Runtime.CompilerServices;
namespace Example
{
    public class Clock
    {
        public static string Text() => "ok";
        public static string? MaybeText() => "ok";
    }
    public static class Ext
    {
        public static string Observe(this string receiver, [CallerArgumentExpression("receiver")] string expr = null!) => expr;
        public static string Pass(this string receiver) => receiver;
    }
    public class C
    {
        public string DirectObserved() => global::Example.Clock.Text().Observe();
        public string? ConditionalObserved() => global::Example.Clock.MaybeText()?.Observe();
        public string NonObserving() => global::Example.Clock.Text().Pass();
    }
}
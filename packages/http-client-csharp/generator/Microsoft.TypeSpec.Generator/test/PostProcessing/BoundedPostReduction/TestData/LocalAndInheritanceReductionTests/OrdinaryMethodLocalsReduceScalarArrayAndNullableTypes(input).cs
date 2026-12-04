namespace Example
{
    public class D {}
    public struct S {}
    public class C
    {
        public object? M()
        {
            global::Example.D a = new D();
            global::Example.D[] b = new D[0];
            global::Example.D? c = null;
            global::Example.S? d = null;
            return (object?)a ?? (object?)b ?? (object?)c ?? d;
        }
    }
}
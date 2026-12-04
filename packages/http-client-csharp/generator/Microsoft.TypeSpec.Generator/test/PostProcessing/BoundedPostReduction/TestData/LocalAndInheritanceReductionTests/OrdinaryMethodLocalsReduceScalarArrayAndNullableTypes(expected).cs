namespace Example
{
    public class D {}
    public struct S {}
    public class C
    {
        public object? M()
        {
            D a = new D();
            D[] b = new D[0];
            D? c = null;
            S? d = null;
            return (object?)a ?? (object?)b ?? (object?)c ?? d;
        }
    }
}
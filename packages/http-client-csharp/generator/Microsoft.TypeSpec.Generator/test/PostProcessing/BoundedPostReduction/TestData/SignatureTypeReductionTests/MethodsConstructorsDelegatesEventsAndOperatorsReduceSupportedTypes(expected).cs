namespace Example
{
    public class D {}
    public struct S {}
    public class Box<T> {}
    public delegate D? Callback(D[] items, S? count);
    public class C
    {
        public C(D dep, D[] items, S? count) {}
        public D Scalar(D input) => input;
        public D[] ArrayMethod(S? value) => null!;
        public Box<string?> GenericMethod(Box<string?> value) => value;
        public event Callback? Changed;
        public event Callback ExplicitChanged { add {} remove {} }
        public static D? operator +(C left, D[] right) => null;
        public static implicit operator D?(C value) => null;
    }
}
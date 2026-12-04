namespace Example
{
    public class D {}
    public struct S {}
    public class Box<T> {}
    public delegate global::Example.D? Callback(global::Example.D[] items, global::Example.S? count);
    public class C
    {
        public C(global::Example.D dep, global::Example.D[] items, global::Example.S? count) {}
        public global::Example.D Scalar(global::Example.D input) => input;
        public global::Example.D[] ArrayMethod(global::Example.S? value) => null!;
        public global::Example.Box<string?> GenericMethod(global::Example.Box<string?> value) => value;
        public event global::Example.Callback? Changed;
        public event global::Example.Callback ExplicitChanged { add {} remove {} }
        public static global::Example.D? operator +(C left, global::Example.D[] right) => null;
        public static implicit operator global::Example.D?(C value) => null;
    }
}
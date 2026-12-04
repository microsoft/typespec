#nullable disable
namespace Example
{
    public class D {}
    public struct S {}
    public class Box<T> {}
    public class C
    {
        public global::Example.D Field;
        public global::Example.D[] ArrayField;
        public global::Example.S? NullableValueField;
        public global::Example.Box<string> GenericField;
        public global::Example.D Prop { get; set; }
        public global::Example.D[,] MatrixProp { get; set; }
        public global::Example.Box<int> GenericProp { get; set; }
    }
}
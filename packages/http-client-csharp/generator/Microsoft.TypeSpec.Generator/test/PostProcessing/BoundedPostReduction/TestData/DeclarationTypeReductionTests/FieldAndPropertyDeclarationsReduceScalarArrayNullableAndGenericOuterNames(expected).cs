#nullable disable
namespace Example
{
    public class D {}
    public struct S {}
    public class Box<T> {}
    public class C
    {
        public D Field;
        public D[] ArrayField;
        public S? NullableValueField;
        public Box<string> GenericField;
        public D Prop { get; set; }
        public D[,] MatrixProp { get; set; }
        public Box<int> GenericProp { get; set; }
    }
}
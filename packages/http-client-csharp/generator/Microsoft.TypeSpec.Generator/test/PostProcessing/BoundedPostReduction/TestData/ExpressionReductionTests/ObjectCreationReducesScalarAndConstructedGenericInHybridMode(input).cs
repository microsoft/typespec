using System.Collections.Generic;
namespace Example
{
    public class D {}
    public class C
    {
        public object M1() => new global::Example.D();
        public object M2() => new global::System.Collections.Generic.List<int>();
    }
}
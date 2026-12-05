using System.Collections.Generic;
namespace Example
{
    public class D {}
    public class C
    {
        public object M1() => new D();
        public object M2() => new List<int>();
    }
}
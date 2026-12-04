using System.Collections.Generic;
namespace Example
{
    public class Foo {}
    public class Box<T> {}
    public class C
    {
        public Dictionary<string, Box<Foo>> Map { get; } =
            new Dictionary<string, Box<Foo>>();
    }
}
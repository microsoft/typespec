using System.Collections.Generic;
namespace Example
{
    public class Foo {}
    public class Box<T> {}
    public class C
    {
        public global::System.Collections.Generic.Dictionary<string, global::Example.Box<global::Example.Foo>> Map { get; } =
            new global::System.Collections.Generic.Dictionary<string, global::Example.Box<global::Example.Foo>>();
    }
}
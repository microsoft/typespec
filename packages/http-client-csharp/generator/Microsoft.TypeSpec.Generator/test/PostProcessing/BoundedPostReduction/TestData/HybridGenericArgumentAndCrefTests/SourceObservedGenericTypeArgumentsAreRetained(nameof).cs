using System.Collections.Generic;
namespace Example
{
    public class Foo {}
    public class C
    {
        public string M() => nameof(global::System.Collections.Generic.List<global::Example.Foo>);
    }
}
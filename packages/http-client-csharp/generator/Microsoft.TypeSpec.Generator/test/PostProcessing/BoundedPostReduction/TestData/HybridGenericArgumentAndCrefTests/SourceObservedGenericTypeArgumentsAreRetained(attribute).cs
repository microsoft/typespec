using System;
using System.Runtime.CompilerServices;
namespace Example
{
    public class Foo {}
    public class Box<T> {}
    public sealed class CaptureAttribute : Attribute
    {
        public CaptureAttribute(Type value, [CallerArgumentExpression("value")] string text = null) { }
    }
    [Capture(typeof(Box<global::Example.Foo>))]
    public class C {}
}
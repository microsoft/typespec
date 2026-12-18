using System;
using System.Linq;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class SharedAliasBridgeRuntime
    {
        public static void Run(bool nullableValue)
        {
            var methods = typeof(SampleModelFactory).GetMethods().Where(method => method.Name == "Payload").ToArray();
            var first = methods.Single(method => method.GetParameters().Length == 1);
            var second = methods.Single(method => method.GetParameters().Length == 2 && method.GetParameters()[1].Name == "second");
            object value = nullableValue ? 0 : new Uri("https://example.test/first");
            var a = (Payload)first.Invoke(null, new[] { value });
            Assert.AreEqual(value, typeof(Payload).GetProperty("First").GetValue(a));
            Assert.IsNull(a.Settings.Second);
            var b = (Payload)second.Invoke(null, new object[] { 1, value });
            Assert.AreEqual(value, typeof(Payload).GetProperty("Second").GetValue(b));
            Assert.IsNull(b.Settings.First);
            var absent = (Payload)first.Invoke(null, new object[] { null });
            Assert.IsNull(absent.Settings);
        }
    }
}

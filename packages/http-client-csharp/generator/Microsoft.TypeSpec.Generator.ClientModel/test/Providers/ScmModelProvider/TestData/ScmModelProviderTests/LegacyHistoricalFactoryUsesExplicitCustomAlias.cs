using System;
using System.ClientModel.Primitives;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class HistoricalCustomAliasRuntime
    {
        public static void Run(string shape)
        {
            var factory = typeof(SampleModelFactory).GetMethods().Single(method => method.Name == "Payload" &&
                method.GetParameters().Single().ParameterType != typeof(Settings));
            object input = shape == "bytes" ? new byte[] { 1, 2, 3 } : new Uri("https://example.test/definition");
            var model = (Payload)factory.Invoke(null, new[] { input });
            var actual = typeof(Payload).GetProperty("LegacyValue").GetValue(model);
            Assert.AreEqual(input, actual);
            var absent = (Payload)factory.Invoke(null, new object[] { null });
            Assert.IsNull(typeof(Payload).GetProperty("LegacyValue").GetValue(absent));
            Assert.IsNull(absent.Settings);
            if (shape != "readonly")
            {
                foreach (var format in new[] { "W", "J" })
                {
                    using var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions(format)));
                    Assert.AreEqual(shape == "bytes" ? "AQID" : ((Uri)input).AbsoluteUri,
                        json.RootElement.GetProperty("settings").GetProperty("value").GetString());
                }
            }
        }
    }
}

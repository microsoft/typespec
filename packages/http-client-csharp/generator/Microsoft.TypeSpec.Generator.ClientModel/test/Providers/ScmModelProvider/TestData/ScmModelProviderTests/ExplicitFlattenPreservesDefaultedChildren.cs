using System.ClientModel.Primitives;
using System.Text.Json;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class DefaultedChildrenRuntime
    {
        public static void Run()
        {
            var inner = new Details();
            var model = new Payload();
            Assert.AreEqual(inner.Enabled, model.Enabled);
            Assert.AreEqual(inner.Count, model.Count);
            model.Enabled = true;
            Assert.AreEqual(inner.Count, model.Count);
            using var json = JsonDocument.Parse(((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions("W")));
            Assert.IsTrue(json.RootElement.GetProperty("details").GetProperty("enabled").GetBoolean());
            model.Count = 9;
            Assert.AreEqual(9, model.Count);
        }
    }
}

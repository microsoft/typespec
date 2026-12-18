using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class AbsentRequiredWrapperRuntime
    {
        public static void Run()
        {
            var model = new Payload();
            Assert.IsNull(model.Details);
            Assert.AreEqual("{\"details\":null}", ((IPersistableModel<Payload>)model).Write(new ModelReaderWriterOptions("W")).ToString());
        }
    }
}

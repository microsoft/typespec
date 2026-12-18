using System;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class ReadonlyCustomConstructorRuntime
    {
        public static void Run()
        {
            var expected = new Uri("https://kept.example/error");
            var model = SampleModelFactory.Payload(legacyError: expected);
            if (!ReferenceEquals(model.LegacyError, expected))
            {
                throw new InvalidOperationException("The existing readonly-storage constructor was bypassed.");
            }
        }
    }
}

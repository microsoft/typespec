using System;
using System.Collections.Generic;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class CanonicalPropertyRuntime
    {
        public static void Run()
        {
            IReadOnlyDictionary<string, string> expected = new Dictionary<string, string> { ["kept"] = "value" };
            var model = SampleModelFactory.Payload(retired: "unused", properties: expected);
            if (!ReferenceEquals(model.Properties, expected) || model.Properties["kept"] != "value")
            {
                throw new InvalidOperationException("The canonical dictionary argument was discarded.");
            }
        }
    }
}

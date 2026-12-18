using System;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class WholeObjectAliasRuntime
    {
        public static void Run()
        {
            var settings = new Settings { Value = "https://kept.example/", Sibling = "kept" };
            var model = SampleModelFactory.Payload(settings, new Uri("https://must-not-overwrite.example"), retired: null);
            if (!ReferenceEquals(model.Settings, settings) || settings.Value != "https://kept.example/" || settings.Sibling != "kept")
            {
                throw new InvalidOperationException("Historical alias mutated or replaced caller-owned settings.");
            }
        }
    }
}

using System;
using Sample.Models;
namespace Sample
{
    public partial class SampleContext { public static SampleContext Default { get; } = new SampleContext(); }
    public static class EquivalentAliasRuntime
    {
        public static void Run(bool reverse)
        {
            var first = new Uri("https://first.example");
            var second = new Uri("https://second.example");
            if (reverse)
            {
                _ = SampleModelFactory.Payload(retired: null, secondValue: second, firstValue: first);
            }
            else
            {
                _ = SampleModelFactory.Payload(firstValue: first, secondValue: second, retired: null);
            }
        }
    }
}

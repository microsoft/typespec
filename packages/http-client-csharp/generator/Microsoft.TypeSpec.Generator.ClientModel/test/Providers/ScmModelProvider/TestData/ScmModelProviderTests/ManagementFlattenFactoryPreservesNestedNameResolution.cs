// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Linq;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class LegacyFactoryNameResolutionRuntime
    {
        public static void Run(bool contextualNameMatches)
        {
            var empty = SampleModelFactory.Payload();
            if (empty.Properties != null)
            {
                throw new InvalidOperationException("Omitted values must leave the outer wrapper absent.");
            }

            var supplied = SampleModelFactory.Payload(vmGalleryApplications: new[] { "legacy-value" });
            if (contextualNameMatches)
            {
                if (supplied.Properties?.VmGalleryApplications?.Single() != "legacy-value")
                {
                    throw new InvalidOperationException("Matching nested names must retain the supplied collection.");
                }
            }
            else if (supplied.Properties != null)
            {
                throw new InvalidOperationException("Legacy contextual renaming drops the value and leaves the wrapper absent.");
            }

            var sibling = SampleModelFactory.Payload(name: "kept", vmGalleryApplications: new[] { "legacy-value" });
            if (sibling.Properties?.Name != "kept" || !contextualNameMatches && sibling.Properties.VmProfile != null)
            {
                throw new InvalidOperationException("A retained sibling must not reconstruct the historically dropped profile.");
            }
        }
    }
}

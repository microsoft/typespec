// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.TypeSpec.Generator.Tests.Providers.ModelProviders
{
    public class FrameworkWithNewHTTPMethod { }
}

namespace Sample.Models
{
    public partial class DerivedModel : Microsoft.TypeSpec.Generator.Tests.Providers.ModelProviders.FrameworkWithNewHTTPMethod
    {
        public string HTTPMethod { get; set; }
    }
}

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.Providers
{
    public class ChangeTrackingEmissionTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void FixedMembersAreUnqualified(bool list)
        {
            MockHelpers.LoadMockGenerator();
            TypeProvider provider = list ? new ChangeTrackingListDefinition() : new ChangeTrackingDictionaryDefinition();
            var content = new TypeProviderWriter(provider).Write().Content;
            var ensureMethod = list ? "EnsureList" : "EnsureDictionary";

            StringAssert.Contains("IsUndefined", content);
            StringAssert.DoesNotContain("this.IsUndefined", content);
            StringAssert.Contains(ensureMethod + "()", content);
            StringAssert.DoesNotContain("this." + ensureMethod, content);
            StringAssert.Contains("return GetEnumerator();", content);
            StringAssert.DoesNotContain("this.GetEnumerator()", content);
        }
    }
}

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public static class Consumer
    {
        public static string[] Read()
        {
            var value = new DerivedModel(account: "account-value", sourceIoStream: "source-value");
            return new[] { value.Account, value.SourceIOStream };
        }
    }
}

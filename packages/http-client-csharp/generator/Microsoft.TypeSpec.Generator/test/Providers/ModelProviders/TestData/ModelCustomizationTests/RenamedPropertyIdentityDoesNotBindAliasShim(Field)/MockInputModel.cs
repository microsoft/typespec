// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    public partial class MockInputModel
    {
        [CodeGenMember("PublicIPHTTPAddress")]
        private string _address;
        public string PublicIPHTTPAddress => _address;
    }
}

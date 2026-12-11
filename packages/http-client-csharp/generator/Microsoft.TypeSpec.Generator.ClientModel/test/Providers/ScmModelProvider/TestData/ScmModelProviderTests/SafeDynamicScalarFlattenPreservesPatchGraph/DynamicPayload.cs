// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#pragma warning disable SCME0001
using System.ClientModel.Primitives;
using System.Text.Json.Serialization;

namespace Sample.Models
{
    public partial class DynamicPayload
    {
        private JsonPatch _patch;

        [JsonIgnore]
        public ref JsonPatch Patch => ref _patch;
    }
}

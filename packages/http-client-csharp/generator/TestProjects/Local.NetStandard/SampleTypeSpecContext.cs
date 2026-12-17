// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ClientModel.Primitives;
using SampleTypeSpec.Models.Custom;

namespace SampleTypeSpec
{
    [ModelReaderWriterBuildable(typeof(Friend))]
    public partial class SampleTypeSpecContext : ModelReaderWriterContext
    {
    }
}

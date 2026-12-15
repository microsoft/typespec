// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class Payload
    {
        public string Name { get; set; }
        public int Id { get; set; }
    }
}

namespace Sample
{
    public static partial class SampleModelFactory
    {
        public static Models.Payload Payload(string name = default, int id = default) => null;
    }
}

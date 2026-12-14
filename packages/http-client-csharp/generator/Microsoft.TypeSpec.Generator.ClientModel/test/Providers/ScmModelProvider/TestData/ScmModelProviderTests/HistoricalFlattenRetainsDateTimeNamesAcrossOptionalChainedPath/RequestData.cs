// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace Sample.Models
{
    [AttributeUsage(AttributeTargets.Property)]
    internal sealed class WirePathAttribute(string path) : Attribute
    {
        public string Path { get; } = path;
    }

    public partial class RequestData
    {
        [WirePath("properties.startDateTime")]
        public global::System.DateTimeOffset? StartOn { get; set; }

        [WirePath("properties.endDateTime")]
        public global::System.DateTimeOffset? EndOn { get; set; }
    }
}
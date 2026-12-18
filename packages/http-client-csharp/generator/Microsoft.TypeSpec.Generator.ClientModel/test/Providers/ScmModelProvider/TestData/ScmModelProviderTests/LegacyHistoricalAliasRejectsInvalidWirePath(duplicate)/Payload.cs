// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace Sample.Models
{
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
    internal sealed class WirePathAttribute(string path) : Attribute { }

    public partial class Payload
    {
        public static int AliasSetterCalls;

        [WirePath("settings.value")]
        [WirePath("settings.value")]
        public Uri LegacyValue
        {
            get => Settings?.Value is null ? null : new Uri(Settings.Value);
            set
            {
                AliasSetterCalls++;
                Settings ??= new Settings();
                Settings.Value = value?.AbsoluteUri;
            }
        }
    }
}

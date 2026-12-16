// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Snippets;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.ClientModel.Snippets
{
    internal static class ConfigurationSectionSnippets
    {
        public static ScopedApi<IConfigurationSection> GetSection(this ScopedApi<IConfigurationSection> section, string key)
            => section.Invoke(nameof(IConfiguration.GetSection), Literal(key)).As<IConfigurationSection>();

        public static ScopedApi<bool> Exists(this ScopedApi<IConfigurationSection> section)
            => section.Invoke(nameof(ConfigurationExtensions.Exists)).As<bool>();

        public static ScopedApi<IEnumerable<IConfigurationSection>> GetChildren(this ScopedApi<IConfigurationSection> section)
            => section.Invoke(nameof(IConfiguration.GetChildren)).As<IEnumerable<IConfigurationSection>>();

        public static ValueExpression Value(this ScopedApi<IConfigurationSection> section)
            => section.Property(nameof(IConfigurationSection.Value));
    }
}

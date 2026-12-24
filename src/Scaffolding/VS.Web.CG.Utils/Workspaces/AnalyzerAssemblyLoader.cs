// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;

namespace Microsoft.VisualStudio.Web.CodeGeneration.Utils
{
    internal sealed class AnalyzerAssemblyLoader : IAnalyzerAssemblyLoader, IDisposable
    {
        private readonly ConcurrentDictionary<string, string> _dependencies = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, AnalyzerLoadContext> _contexts = new();

        public void AddDependencyLocation(string fullPath)
        {
            _dependencies.TryAdd(Path.GetFileNameWithoutExtension(fullPath), fullPath);
        }

        public Assembly LoadFromPath(string fullPath)
        {
            var directory = Path.GetDirectoryName(fullPath);
            return _contexts.GetOrAdd(directory, path => new AnalyzerLoadContext(path, _dependencies))
                .LoadFromAssemblyPath(fullPath);
        }

        public void Dispose()
        {
            foreach (var context in _contexts.Values)
            {
                context.Unload();
            }
        }

        private sealed class AnalyzerLoadContext : AssemblyLoadContext
        {
            private readonly string _directory;
            private readonly ConcurrentDictionary<string, string> _dependencies;

            public AnalyzerLoadContext(string directory, ConcurrentDictionary<string, string> dependencies)
                : base(isCollectible: true)
            {
                _directory = directory;
                _dependencies = dependencies;
            }

            protected override Assembly Load(AssemblyName assemblyName)
            {
                // Generators must use the host's Roslyn types to implement its generator interfaces.
                if (assemblyName.Name == "Microsoft.CodeAnalysis" || assemblyName.Name == "Microsoft.CodeAnalysis.CSharp")
                {
                    return Default.LoadFromAssemblyName(assemblyName);
                }

                var path = Path.Combine(_directory, assemblyName.Name + ".dll");
                if (File.Exists(path) || _dependencies.TryGetValue(assemblyName.Name, out path))
                {
                    return LoadFromAssemblyPath(path);
                }

                return null;
            }
        }
    }
}

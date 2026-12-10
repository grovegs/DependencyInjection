using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Xml.Linq;

using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.UnityLinker;

using UnityEngine;
using UnityEngine.Assemblies;

namespace GroveGames.DependencyInjection.Unity.Editor
{
    internal sealed class DependencyInjectionLinkerProcessor : IUnityLinkerProcessor
    {
        public const string FileName = "GroveGames.DependencyInjection.link.xml";

        public int callbackOrder => 0;

        public string GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data)
        {
            var directory = Path.Combine(Application.dataPath, "..", "Library", "GroveGames");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, FileName);
            var members = new List<MethodBase>(TypeCache.GetMethodsWithAttribute<InjectAttribute>());
            AddInjectConstructors(members);
            File.WriteAllText(path, BuildLinkXml(members));
            return path;
        }

        private static void AddInjectConstructors(List<MethodBase> members)
        {
            var injectAssembly = typeof(InjectAttribute).Assembly.GetName().Name;

            foreach (var assembly in CurrentAssemblies.GetLoadedAssemblies())
            {
                if (assembly.IsDynamic || !References(assembly, injectAssembly))
                {
                    continue;
                }

                Type[] types;

                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException exception)
                {
                    types = Array.FindAll(exception.Types, static type => type != null)!;
                }

                foreach (var type in types)
                {
                    foreach (var constructor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (constructor.IsDefined(typeof(InjectAttribute), false))
                        {
                            members.Add(constructor);
                        }
                    }
                }
            }
        }

        private static bool References(Assembly assembly, string name)
        {
            if (assembly.GetName().Name == name)
            {
                return true;
            }

            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name == name)
                {
                    return true;
                }
            }

            return false;
        }

        public static string BuildLinkXml(IEnumerable<MethodBase> methods)
        {
            var assemblies = new SortedDictionary<string, SortedDictionary<string, SortedSet<string>>>(StringComparer.Ordinal);

            foreach (var method in methods)
            {
                var type = method.DeclaringType;

                if (type == null || type.FullName == null)
                {
                    continue;
                }

                var assemblyName = type.Assembly.GetName().Name;

                if (!assemblies.TryGetValue(assemblyName, out var types))
                {
                    types = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
                    assemblies.Add(assemblyName, types);
                }

                var typeName = type.FullName.Replace('+', '/');

                if (!types.TryGetValue(typeName, out var methodNames))
                {
                    methodNames = new SortedSet<string>(StringComparer.Ordinal);
                    types.Add(typeName, methodNames);
                }

                methodNames.Add(method.Name);
            }

            var linker = new XElement("linker");

            foreach (var assembly in assemblies)
            {
                var assemblyElement = new XElement("assembly", new XAttribute("fullname", assembly.Key), new XAttribute("ignoreIfMissing", "1"));

                foreach (var type in assembly.Value)
                {
                    var typeElement = new XElement("type", new XAttribute("fullname", type.Key), new XAttribute("preserve", "nothing"));

                    foreach (var methodName in type.Value)
                    {
                        typeElement.Add(new XElement("method", new XAttribute("name", methodName)));
                    }

                    assemblyElement.Add(typeElement);
                }

                linker.Add(assemblyElement);
            }

            return linker.ToString();
        }
    }
}

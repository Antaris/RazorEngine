using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text;
using System.Threading.Tasks;

namespace RazorEngine.Compilation.ReferenceResolver
{
    /// <summary>
    /// Resolves the assemblies by using all currently loaded assemblies. See <see cref="IReferenceResolver"/>
    /// </summary>
    public class UseCurrentAssembliesReferenceResolver : IReferenceResolver
    {
        private static readonly ConcurrentDictionary<string, bool> EmbeddedDelegateCache =
            new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// See <see cref="IReferenceResolver.GetReferences"/>
        /// </summary>
        /// <param name="context"></param>
        /// <param name="includeAssemblies"></param>
        /// <returns></returns>
        public IEnumerable<CompilerReference> GetReferences(TypeContext context = null, IEnumerable<CompilerReference> includeAssemblies = null)
        {
            return CompilerServicesUtility
                   .GetLoadedAssemblies()
                   .Where(IsValidAssembly)
                   .GroupBy(a => a.GetName().Name).Select(grp => grp.First(y => y.GetName().Version == grp.Max(x => x.GetName().Version))) // only select distinct assemblies based on FullName to avoid loading duplicate assemblies
                   .Select(a => CompilerReference.From(a))
                   .Concat(includeAssemblies ?? Enumerable.Empty<CompilerReference>());
        }

        /// <summary>
        /// Assemblies loaded from memory, and some host assemblies (for example Azure Functions native helpers),
        /// throw when <see cref="Assembly.Location"/> is read. Skip those instead of failing reference resolution.
        /// </summary>
        private static bool IsValidAssembly(Assembly assembly)
        {
            if (assembly == null || assembly.IsDynamic)
                return false;

            try
            {
                var location = assembly.Location;
                if (string.IsNullOrEmpty(location) || !File.Exists(location))
                    return false;
                if (location.IndexOf(CompilerServiceBase.DynamicTemplateNamespace, StringComparison.Ordinal) >= 0)
                    return false;
                // Mono's Facades re-export types that already live in mscorlib. mcs then
                // reports those types as defined more than once. Full framework does not
                // load that set, so this only applies when the Mono runtime is present.
                if (Type.GetType("Mono.Runtime") != null && IsMonoFacade(location))
                    return false;
                // Some hosts (the NUnit/TestCentric adapter, for example) load assemblies that
                // embed their own System.Func`2 / System.Action`3. mcs then reports those
                // delegates as defined both here and in mscorlib.
                if (EmbeddedDelegateCache.GetOrAdd(location, _ => DefinesEmbeddedBclDelegates(assembly)))
                    return false;
                return true;
            }
            catch (NotSupportedException)
            {
                // Assembly.Location throws NotSupportedException when the assembly has no filesystem path.
                return false;
            }
            catch (SecurityException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                // File.Exists rejects malformed paths.
                return false;
            }
            catch (PathTooLongException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool IsMonoFacade(string location)
        {
            return location.IndexOf("/Facades/", StringComparison.OrdinalIgnoreCase) >= 0
                || location.IndexOf("\\Facades\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool DefinesEmbeddedBclDelegates(Assembly assembly)
        {
            if (assembly == null)
                return false;
            if (string.Equals(assembly.GetName().Name, "mscorlib", StringComparison.OrdinalIgnoreCase))
                return false;

            Type[] types;
            try
            {
                types = assembly.GetExportedTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types;
            }
            catch (Exception)
            {
                return false;
            }

            if (types == null)
                return false;

            foreach (var type in types)
            {
                if (type == null || type.Assembly != assembly)
                    continue;
                if (type.Namespace == "System" && (type.Name == "Func`2" || type.Name == "Action`3"))
                    return true;
            }
            return false;
        }
    }
}

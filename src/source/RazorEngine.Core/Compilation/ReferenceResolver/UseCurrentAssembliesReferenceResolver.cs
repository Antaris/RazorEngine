using System;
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
                return !string.IsNullOrEmpty(location)
                    && File.Exists(location)
                    && location.IndexOf(CompilerServiceBase.DynamicTemplateNamespace, StringComparison.Ordinal) < 0;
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
    }
}

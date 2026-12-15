using Microsoft.AspNetCore.Razor;
using Microsoft.CSharp;
using NUnit.Framework;
using RazorEngine.Compilation;
using RazorEngine.Configuration;
using RazorEngine.Templating;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Remoting;
using System.Security;
using System.Security.Permissions;
using System.Security.Policy;
using System.Text;

namespace Test.RazorEngine
{
    /// <summary>
    /// Runs inside a partially trusted AppDomain. RazorEngine itself is on the full-trust
    /// list so the engine can compile; the domain grant is not unrestricted, which is the
    /// case <see cref="CompilerServiceBase.ShouldCompileInMemory"/> has to notice.
    /// </summary>
    public class PartialTrustProbe : global::RazorEngine.CrossAppDomainObject
    {
        public string DescribeTrust()
        {
            return CompilerServiceBase.CurrentDomainIsFullyTrusted() ? "full" : "partial";
        }

        /// <summary>
        /// Compiles with CodeDom and Debug off. Returns "disk:..." when the template
        /// assembly was loaded from a file. Assembly.Load(byte[]) leaves Location empty
        /// and no temp folder. A partial-trust caller that can see a real path is denied
        /// PathDiscovery; that denial means the assembly has a file location.
        /// </summary>
        public string CompileCodeDom(bool disableTempFileLocking)
        {
            string key = disableTempFileLocking ? "sandbox-disk-unlock" : "sandbox-disk";
            var cache = new DefaultCachingProvider(delegate(string path) { });
            var config = new TemplateServiceConfiguration();
            config.Debug = false;
            config.DisableTempFileLocking = disableTempFileLocking;
            config.CachingProvider = cache;
            config.CompilerServiceFactory = new DefaultCompilerServiceFactory();
            using (var service = RazorEngineService.Create(config))
            {
                string output = service.RunCompile("hi", key, null, (object)null);
                if (output == null || output.Trim() != "hi")
                    return "bad-output:" + output;

                ICompiledTemplate compiled;
                var templateKey = new NameOnlyTemplateKey(key, ResolveType.Global, null);
                if (!cache.TryRetrieveTemplate(templateKey, null, out compiled) || compiled == null)
                    return "not-cached";

                string folder = compiled.CompilationData.TmpFolder;
                if (string.IsNullOrEmpty(folder))
                    return "in-memory";

                string location = null;
                bool locationIsFile = false;
                try
                {
                    location = compiled.TemplateAssembly == null ? null : compiled.TemplateAssembly.Location;
                    locationIsFile = !string.IsNullOrEmpty(location);
                }
                catch (SecurityException)
                {
                    // PathDiscovery is denied for a non-empty location. In-memory loads have none.
                    locationIsFile = true;
                }
                if (!locationIsFile)
                    return "loaded-from-bytes:" + folder;
                return "disk:" + (string.IsNullOrEmpty(location) ? folder : location);
            }
        }

        /// <summary>
        /// The CVE-2021-46703 shape: wrap an expression and ask the template to Compile() it.
        /// A partial-trust caller must be rejected before the unrestricted assert.
        /// Returns "security:..." when that happens, "wrote-file" when the escape works.
        /// </summary>
        public string TryCompileExpression(string file)
        {
            try
            {
                Expression<Action> exp = () => File.WriteAllText(file, "BAD DATA");
                object wrapped = RazorDynamicObject.Create(exp);
                const string template = @"
@{
    System.Action compiled = Model.Compile();
    compiled();
}";
                var cache = new DefaultCachingProvider(delegate(string path) { });
                var config = new TemplateServiceConfiguration();
                config.Debug = false;
                config.DisableTempFileLocking = false;
                config.CachingProvider = cache;
                config.CompilerServiceFactory = new DefaultCompilerServiceFactory();
                using (var service = RazorEngineService.Create(config))
                {
                    service.RunCompile(template, "cve-2021-46703", null, wrapped);
                }
                return File.Exists(file) ? "wrote-file" : "no-exception";
            }
            catch (Exception ex)
            {
                if (File.Exists(file))
                    return "wrote-file:" + Describe(ex);
                if (ContainsMessage(ex, "cannot compile or invoke delegates"))
                    return "security:" + Describe(ex);
                return "other:" + Describe(ex);
            }
        }

        private static bool ContainsMessage(Exception ex, string fragment)
        {
            for (Exception cur = ex; cur != null; cur = cur.InnerException)
            {
                if (cur.Message != null && cur.Message.IndexOf(fragment, StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        private static string Describe(Exception ex)
        {
            var text = new StringBuilder();
            for (Exception cur = ex; cur != null; cur = cur.InnerException)
            {
                text.Append(cur.GetType().FullName);
                text.Append(": ");
                text.Append(cur.Message);
                text.Append(" | ");
            }
            return text.ToString();
        }
    }

    /// <summary>
    /// Partial-trust AppDomain checks. Mono does not enforce Code Access Security, so these
    /// tests run on the Windows CI leg (.NET Framework) and are ignored on Linux.
    /// </summary>
    [TestFixture]
    public class PartialTrustCompilationTestFixture
    {
        [Test]
        public void InMemoryCompilation_RequiresFullTrustAndDebugOff()
        {
            bool trusted = CompilerServiceBase.CurrentDomainIsFullyTrusted();
            Assert.IsFalse(CompilerServiceBase.ShouldCompileInMemory(true));
            Assert.AreEqual(trusted, CompilerServiceBase.ShouldCompileInMemory(false));
        }

        [Test, NonParallelizable]
        public void PartialTrustDomain_CodeDomStaysOnDisk()
        {
            string withLock = RunInSandbox(probe => probe.CompileCodeDom(false));
            Assert.IsTrue(withLock.StartsWith("disk:"), withLock);

            string withoutLock = RunInSandbox(probe => probe.CompileCodeDom(true));
            Assert.IsTrue(withoutLock.StartsWith("disk:"), withoutLock);
        }

        [Test, NonParallelizable]
        public void PartialTrustDomain_DynamicCompileIsRejected()
        {
            string file = Path.Combine(Path.GetTempPath(), "razorengine-" + Path.GetRandomFileName());
            try
            {
                string result = RunInSandbox(probe => probe.TryCompileExpression(file));
                Assert.IsFalse(File.Exists(file), result);
                Assert.IsTrue(result.StartsWith("security:"), result);
            }
            finally
            {
                if (File.Exists(file))
                    File.Delete(file);
            }
        }

        private static T RunInSandbox<T>(Func<PartialTrustProbe, T> call)
        {
            if (Type.GetType("Mono.Runtime") != null)
                Assert.Ignore("Mono does not enforce Code Access Security.");

            AppDomain domain = CreateSandbox();
            try
            {
                ObjectHandle handle = Activator.CreateInstanceFrom(
                    domain,
                    typeof(PartialTrustProbe).Assembly.Location,
                    typeof(PartialTrustProbe).FullName);
                var probe = (PartialTrustProbe)handle.Unwrap();
                try
                {
                    string trust = probe.DescribeTrust();
                    Assert.AreEqual("partial", trust, "Sandbox domain was fully trusted, so the gate would not trip.");
                    return call(probe);
                }
                finally
                {
                    probe.Dispose();
                }
            }
            finally
            {
                AppDomain.Unload(domain);
            }
        }

        private static AppDomain CreateSandbox()
        {
            var evidence = new Evidence();
            evidence.AddHostEvidence(new Zone(SecurityZone.Internet));
            PermissionSet grant = SecurityManager.GetStandardSandbox(evidence);
            var setup = new AppDomainSetup();
            setup.ApplicationBase = AppDomain.CurrentDomain.SetupInformation.ApplicationBase;
            // The domain grant stays partial, so IsFullyTrusted is false and a template
            // loaded from disk stays partial trust. Strong-named engine dependencies are
            // on the full-trust list so compilation itself can run.
            StrongName[] fullTrust = FullTrustAssemblies();
            return AppDomain.CreateDomain(
                "RazorEngine-partial-trust",
                null,
                setup,
                grant,
                fullTrust);
        }

        private static StrongName[] FullTrustAssemblies()
        {
            var list = new List<StrongName>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddStrongName(list, seen, typeof(CSharpCodeProvider).Assembly);
            AddStrongName(list, seen, typeof(RazorEngineService).Assembly);
            AddStrongName(list, seen, typeof(RazorTemplateEngine).Assembly);
            AddStrongName(list, seen, typeof(PartialTrustProbe).Assembly);
            string baseDir = AppDomain.CurrentDomain.SetupInformation.ApplicationBase;
            if (!string.IsNullOrEmpty(baseDir) && Directory.Exists(baseDir))
            {
                foreach (string file in Directory.GetFiles(baseDir, "*.dll"))
                {
                    try
                    {
                        AddStrongName(list, seen, AssemblyName.GetAssemblyName(file));
                    }
                    catch (BadImageFormatException)
                    {
                    }
                    catch (FileLoadException)
                    {
                    }
                }
            }
            if (list.Count == 0)
                throw new InvalidOperationException("No strong-named assemblies were found for the sandbox full-trust list.");
            return list.ToArray();
        }

        private static void AddStrongName(List<StrongName> list, HashSet<string> seen, Assembly assembly)
        {
            AddStrongName(list, seen, assembly.GetName());
        }

        private static void AddStrongName(List<StrongName> list, HashSet<string> seen, AssemblyName name)
        {
            byte[] publicKey = name.GetPublicKey();
            if (publicKey == null || publicKey.Length == 0)
                return;
            if (!seen.Add(name.Name))
                return;
            list.Add(new StrongName(new StrongNamePublicKeyBlob(publicKey), name.Name, name.Version));
        }
    }
}

using RazorEngine.Compilation;
using RazorEngine.Compilation.ReferenceResolver;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
#if RAZOR4
using Microsoft.AspNetCore.Razor.Parser;
using Microsoft.AspNetCore.Razor;
#else
using System.Web.Razor.Parser;
using System.Web.Razor;
#endif
using Microsoft.CodeAnalysis.Text;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Permissions;
using Microsoft.CodeAnalysis.Emit;


namespace RazorEngine.Roslyn.CSharp
{
    /// <summary>
    /// Base compiler service class for roslyn compilers
    /// </summary>
    [SecurityCritical]
    public abstract class RoslynCompilerServiceBase : CompilerServiceBase
    {
        [SecuritySafeCritical]
        private class SelectMetadataReference : CompilerReference.ICompilerReferenceVisitor<MetadataReference>
        {
            [SecuritySafeCritical]
            public MetadataReference Visit(Assembly assembly)
            {
                return Visit(assembly.Location);
            }

            [SecuritySafeCritical]
            public MetadataReference Visit(string file)
            {
                return MetadataReference.CreateFromFile(file);
            }

            [SecuritySafeCritical]
            public MetadataReference Visit(Stream stream)
            {
                return MetadataReference.CreateFromStream(stream);
            }

            [SecuritySafeCritical]
            public MetadataReference Visit(byte[] byteArray)
            {
                return MetadataReference.CreateFromImage(byteArray);
            }
        }

        /// <summary>
        /// Required for #line pragmas
        /// </summary>
        [SecurityCritical]
        protected class RazorEngineSourceReferenceResolver : SourceReferenceResolver
        {
            private string _sourceCodeFile;
            /// <summary>
            /// Constructs a new RazorEngineSourceReferenceResolver instance.
            /// </summary>
            /// <param name="sourceCodeFile"></param>
            public RazorEngineSourceReferenceResolver(string sourceCodeFile)
            {
                _sourceCodeFile = sourceCodeFile;
            }

            /// <summary>
            /// Checkts if the current instance equals the given instance.
            /// </summary>
            /// <param name="other"></param>
            /// <returns></returns>
            [SecuritySafeCritical]
            public override bool Equals(object other)
            {
                return object.Equals(this, other);
            }

            /// <summary>
            /// Calculates a hashcode for the current instance.
            /// </summary>
            /// <returns></returns>
            [SecuritySafeCritical]
            public override int GetHashCode()
            {
                return 0;
            }

            /// <summary>
            /// Normalize a path
            /// </summary>
            /// <param name="path"></param>
            /// <param name="baseFilePath"></param>
            /// <returns></returns>
            [SecurityCritical]
            public override string NormalizePath(string path, string baseFilePath)
            {
                if (File.Exists(path))
                {
                    return path;
                }

                if (string.IsNullOrEmpty(baseFilePath))
                {
                    if (string.IsNullOrEmpty(path))
                    {
                        return _sourceCodeFile;
                    }
                    return path;
                }
                else
                {
                    return baseFilePath;
                }
            }

            /// <summary>
            /// Open a path for reading
            /// </summary>
            /// <param name="resolvedPath"></param>
            /// <returns></returns>
            [SecurityCritical]
            public override Stream OpenRead(string resolvedPath)
            {
                throw new NotImplementedException();
            }

            /// <summary>
            /// Resolve a reference.
            /// </summary>
            /// <param name="path"></param>
            /// <param name="baseFilePath"></param>
            /// <returns></returns>
            [SecurityCritical]
            public override string ResolveReference(string path, string baseFilePath)
            {
                throw new NotImplementedException();
            }
        }

        /// <summary>
        /// Creates a new instance of the <see cref="RoslynCompilerServiceBase"/> class.
        /// </summary>
        /// <param name="codeLanguage"></param>
        /// <param name="markupParserFactory"></param>
        [SecuritySafeCritical]
        public RoslynCompilerServiceBase(RazorCodeLanguage codeLanguage, Func<ParserBase> markupParserFactory)
            : base(codeLanguage, new ParserBaseCreator(markupParserFactory))
        {

        }

        /// <summary>
        /// Get a new empty compilation instance from the concrete implementation.
        /// </summary>
        /// <param name="assemblyName"></param>
        /// <returns></returns>
        public abstract Microsoft.CodeAnalysis.Compilation GetEmptyCompilation(string assemblyName);

        /// <summary>
        /// Gets a SyntaxTree from the given source code.
        /// </summary>
        /// <param name="sourceCode"></param>
        /// <param name="sourceCodeFile"></param>
        /// <returns></returns>
        public abstract SyntaxTree GetSyntaxTree(string sourceCode, string sourceCodeFile);

        /// <summary>
        /// Create a empty CompilationOptions with the given namespace usings.
        /// </summary>
        /// <param name="context"></param>
        /// <returns></returns>
        public abstract CompilationOptions CreateOptions(TypeContext context);

        /// <summary>
        /// Check for mono runtime as Roslyn needs to generate portable PDBs for
        /// proper execution on Mono/Unix.
        /// </summary>
        /// <returns></returns>
        private static bool IsMono()
        {
            return Type.GetType("Mono.Runtime") != null;
        }

        /// <summary>
        /// Configures and runs the compiler.
        /// </summary>
        /// <param name="context"></param>
        /// <returns></returns>
        [SecurityCritical]
        public override Tuple<Type, CompilationData> CompileType(TypeContext context)
        {
            var sourceCode = GetCodeCompileUnit(context);
            var assemblyName = GetAssemblyName(context);

            (new PermissionSet(PermissionState.Unrestricted)).Assert();

            // Memory loads (Assembly.Load(byte[])) are fully trusted and would escape a
            // sandbox. Keep the file path for partial trust, for Debug (source and PDB),
            // and for DisableTempFileLocking (the flag only applies to files).
            bool inMemory = UseInMemoryCompilation;
            string tempDir = inMemory ? null : GetTemporaryDirectory();
            var sourceCodeFile = inMemory
                ? String.Format("{0}.{1}", assemblyName, SourceFileExtension)
                : Path.Combine(tempDir, String.Format("{0}.{1}", assemblyName, SourceFileExtension));
            if (!inMemory)
                File.WriteAllText(sourceCodeFile, sourceCode);

            var references = GetAllReferences(context);

            var compilation =
                GetEmptyCompilation(assemblyName)
                .AddSyntaxTrees(
                    GetSyntaxTree(sourceCode, sourceCodeFile))
                .AddReferences(GetMetadataReferences(references));

            compilation =
                compilation
                .WithOptions(
                    CreateOptions(context)
                    .WithOutputKind(OutputKind.DynamicallyLinkedLibrary)
                    .WithPlatform(Platform.AnyCpu)
                    .WithSourceReferenceResolver(new RazorEngineSourceReferenceResolver(sourceCodeFile)));

            string assemblyFile = null;
            string assemblyPdbFile = null;
            var compilationData = new CompilationData(sourceCode, tempDir);
            Stream assemblyStream = null;
            Stream pdbStream = null;
            try
            {
                EmitOptions opts;
                if (inMemory)
                {
                    assemblyStream = new MemoryStream();
                    pdbStream = new MemoryStream();
                    opts = new EmitOptions();
                }
                else
                {
                    assemblyFile = Path.Combine(tempDir, String.Format("{0}.dll", assemblyName));
                    assemblyPdbFile = Path.Combine(tempDir, String.Format("{0}.pdb", assemblyName));
                    assemblyStream = File.Open(assemblyFile, FileMode.Create, FileAccess.ReadWrite);
                    pdbStream = File.Open(assemblyPdbFile, FileMode.Create, FileAccess.ReadWrite);
                    opts = new EmitOptions().WithPdbFilePath(assemblyPdbFile);
                }

                if (IsMono())
                    opts = opts.WithDebugInformationFormat(DebugInformationFormat.PortablePdb);

                var result = compilation.Emit(assemblyStream, pdbStream, options: opts);
                if (!result.Success)
                {
                    var errors =
                        result.Diagnostics.Select(diag =>
                        {
                            var lineSpan = diag.Location.GetLineSpan();
                            return new Templating.RazorEngineCompilerError(
                                string.Format("{0}", diag.GetMessage()),
                                lineSpan.Path,
                                lineSpan.StartLinePosition.Line,
                                lineSpan.StartLinePosition.Character,
                                diag.Id,
                                diag.Severity != DiagnosticSeverity.Error);
                        });

                    throw new Templating.TemplateCompilationException(errors, compilationData, context.TemplateContent);
                }

                Assembly assembly;
                if (inMemory)
                {
                    var rawAssembly = ((MemoryStream)assemblyStream).ToArray();
                    var rawPdb = ((MemoryStream)pdbStream).ToArray();
                    assembly = rawPdb.Length > 0
                        ? Assembly.Load(rawAssembly, rawPdb)
                        : Assembly.Load(rawAssembly);
                }
                else if (DisableTempFileLocking && CurrentDomainIsFullyTrusted())
                {
                    // Close the write handles before reading the bytes back.
                    assemblyStream.Dispose();
                    pdbStream.Dispose();
                    assemblyStream = null;
                    pdbStream = null;
                    assembly = File.Exists(assemblyPdbFile)
                        ? Assembly.Load(File.ReadAllBytes(assemblyFile), File.ReadAllBytes(assemblyPdbFile))
                        : Assembly.Load(File.ReadAllBytes(assemblyFile));
                }
                else
                {
                    // LoadFrom needs the file handles released on some hosts.
                    assemblyStream.Dispose();
                    pdbStream.Dispose();
                    assemblyStream = null;
                    pdbStream = null;
                    assembly = Assembly.LoadFrom(assemblyFile);
                }

                var type = assembly.GetType(DynamicTemplateNamespace + "." + context.ClassName);
                return Tuple.Create(type, compilationData);
            }
            finally
            {
                if (assemblyStream != null)
                    assemblyStream.Dispose();
                if (pdbStream != null)
                    pdbStream.Dispose();
            }
        }

        [SecurityCritical]
        private MetadataReference[] GetMetadataReferences(IEnumerable<CompilerReference> references)
        {
            return references.Select(reference => reference.Visit(new SelectMetadataReference())).ToArray();
        }
    }
}

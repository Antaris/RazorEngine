# RazorEngine

[![Join the chat at https://gitter.im/Antaris/RazorEngine](https://badges.gitter.im/Join%20Chat.svg)](https://gitter.im/Antaris/RazorEngine?utm_source=badge&utm_medium=badge&utm_campaign=pr-badge&utm_content=badge)

This project is searching for new maintainers, so if you want to help write on gitter or start sending PRs :)

*latest* documentation available on https://antaris.github.io/RazorEngine/.


## Build status

[![CI](https://github.com/Antaris/RazorEngine/actions/workflows/ci.yml/badge.svg)](https://github.com/Antaris/RazorEngine/actions/workflows/ci.yml)

## Breaking changes in 5.0

`5.0.0` removes the Code Access Security sandbox. These public types and members are gone:

* `IsolatedRazorEngineService`, including `IConfigCreator`, `LanguageEncodingConfigCreator`, `DefaultConfigCreator`, `SanboxHelper`, and every `Create` overload
* `Engine.IsolatedRazor`
* `IsolatedTemplateService` (the obsolete isolation API)
* `IAppDomainFactory` and `DefaultAppDomainFactory`

`RazorEngineService` and `Engine.Razor` remain for templates you trust. The removed sandbox was not a security boundary.

When `Debug` is false and the current AppDomain is fully trusted, the template assembly is compiled in memory (`Assembly.Load(byte[])`) and no temp folder is kept. A partially trusted AppDomain falls back to the on-disk compile, and that assembly is loaded with `LoadFrom` or `LoadFile`. `5.0.0` used the in-memory load whenever `Debug` was false. `5.0.1` restored the full-trust check (`AppDomain.IsFullyTrusted`). `DisableTempFileLocking` does not turn the byte-array load back on in a partially trusted domain. `Debug` true still writes source and PDBs to a temp folder.

net451 hosts that still enforce Code Access Security must not treat RazorEngine as a sandbox. The assembly is `AllowPartiallyTrustedCallers`. These entry points still matter there:

* `MarshalWrapper.GetResult` asserts an unrestricted permission set only around one `MethodInfo.Invoke`, and only after a partial-trust caller has been refused for delegate and expression compilation (`Compile`, `CompileToMethod`, `CreateDelegate`, `DynamicInvoke`, and members of `System.Linq.Expressions` or `Delegate`). Full-trust callers do not assert.
* `RazorDynamicObject.Create` is public. A partial-trust caller can still wrap an object. `GetResult` is what refuses turning that wrapper into a delegate.
* `CompilationData.DeleteAll` asserts unrestricted and deletes the compilation temp folder. Its constructor is public.

Compiler and loader paths (`CompileType`, `TypeLoader.CreateInstance`) still assert as well. None of this is a security boundary.

## Alternatives and successors

RazorEngine 5.0 removes IsolatedRazorEngineService because its sandbox relied on Code Access Security, which isn't a real security boundary.

[RazorEngineCore](https://github.com/adoconnection/RazorEngineCore) is the closest runtime-from-strings replacement on modern .NET. It has a migration guide at [Switch from RazorEngine cshtml templates](https://github.com/adoconnection/RazorEngineCore/wiki/Switch-from-RazorEngine-cshtml-templates).

* [ASP.NET Core HtmlRenderer](https://learn.microsoft.com/en-us/aspnet/core/blazor/components/render-components-outside-of-aspnetcore) renders `.razor` components to a string on .NET 8+.
* [RazorSlices](https://github.com/DamianEdwards/RazorSlices)
* [Razor.Templating.Core](https://github.com/soundaranbu/Razor.Templating.Core)
* [Fluid](https://github.com/sebastienros/fluid) is a Liquid template language for user-supplied templates. Its README says it isn't a security sandbox, so set its limits and use 3.0.x or later.

None of the Razor-based options, RazorEngine included, is safe for untrusted templates.

## Building

`5.0.0` ships one package, `RazorEngine`, targeting `net451` and Razor 4 (`Microsoft.AspNetCore.Razor`). The .NET 8 SDK is enough to build it. `Microsoft.NETFramework.ReferenceAssemblies` supplies the net451 reference assemblies, so a targeting pack is not required.

```bash
dotnet restore RazorEngine.Core.sln
dotnet build RazorEngine.Core.sln -c Release
dotnet test RazorEngine.Core.sln -c Release
dotnet pack src/source/RazorEngine.Core/RazorEngine.Core.csproj -c Release
```

The test projects run on Windows (full .NET Framework) and on Linux (Mono).

Versions come from git tags with no `v` prefix (`5.0.0`, `5.0.0-beta.1`). `MinVerMinimumMajorMinor` is `5.0`. See `CONTRIBUTING.md` for the release steps.

Projects on `net40` or `net45` should stay on the 3.10.x packages. Those lines are no longer built from this repository. A project on `net451` or later that upgrades from 3.x moves from `System.Web.Razor` to `Microsoft.AspNetCore.Razor`.

## Quickstart

Install the NuGet package. Use `5.0.0` or later on `net451` and above. Use `3.10.x` on `net40` or `net45`.

	Install-Package RazorEngine

A templating engine built on Microsoft's Razor parsing engine, RazorEngine allows you to use Razor syntax to build dynamic templates.
You can find an introduction [here](http://www.asp.net/web-pages/overview/getting-started/introducing-razor-syntax-%28c%29).
All you need to do is use the static `Engine` class (the `Engine.Razor` instance) in the 'RazorEngine' namespace:

```csharp
using RazorEngine;
using RazorEngine.Templating; // For extension methods.

string template = "Hello @Model.Name, welcome to RazorEngine!";
var result =
	Engine.Razor.RunCompile(template, "templateKey", null, new { Name = "World" });
```

> The `RunCompile` method used here is an extension method and you need to open the `RazorEngine.Templating` namespace.

The `"templateKey"` must be unique and after running the above example you can re-run the cached template with this key.

```csharp
// using RazorEngine.Templating; // Dont forget to include this.
var result =
	Engine.Razor.Run("templateKey", null, new { Name = "Max" });
```

The null parameter is the `modelType` and `null` in this case means we use `dynamic` as the type of the model.
You can use a static model as well by providing a type object.

```csharp
// using RazorEngine.Templating; // Dont forget to include this.
var result =
	Engine.Razor.RunCompile("templateKey", typeof(Person), new Person { Name = "Max" });
```

Note that we now re-compile the model with a different type. 
When you do not run the same template a lot of times (like several 1000 times), compiling uses the most time.
So the benefit you get from a static type will most likely not compensate the additional compile time.
Therefore you should either stick to one type for a template (best of both worlds) or just use (the slower) `dynamic` (`null`).
You can specify the `modelType` of a template with the `@model` directive. 
When you do this the `modelType` parameter is ignored, but you should use the same type instance (or `null`) 
on every call to prevent unnecessary re-compilations because of type mismatches in the caching layer.

## Configuration

You can configure RazorEngine with the `TemplateServiceConfiguration` class.

```csharp
var config = new TemplateServiceConfiguration();
// .. configure your instance

var service = RazorEngineService.Create(config);
```

If you want to use the static `Engine` class with this new configuration:

```csharp
Engine.Razor = service;
```


### General Configuration

By default RazorEngine is configured to encode using Html. 
This supports the majority of users but with some configuration changes you can also set it to encode using Raw format 
which is better suited for templates that generate things like javascript, php, C# and others.

```csharp
config.Language = Language.VisualBasic; // VB.NET as template language.
config.EncodedStringFactory = new RawStringFactory(); // Raw string encoding.
config.EncodedStringFactory = new HtmlEncodedStringFactory(); // Html encoding.
```

### Debugging

One thing you might want to enable is the debugging feature:

```csharp
config.Debug = true;
```

When `Debug` is true you can straight up debug into the generated code. 
RazorEngine also supports debugging directly into the template files (normally `.cshtml` files).
As you might see in the above code there is no file to debug into.
To provide RazorEngine with the necessary information you need to tell where the file can be found:

```csharp
// using RazorEngine.Templating; // Dont forget to include this.
string template = "Hello @Model.Name, welcome to RazorEngine!";
string templateFile = "C:/mytemplate.cshtml"
var result =
	Engine.Razor.RunCompile(new LoadedTemplateSource(template, templateFile), "templateKey", null, new { Name = "World" });
```

This time when debugging the template you will jump right into the template file.

### Set a template manager

The API is designed around the idea that you do not have the templates sitting around in the source code 
(while you can do that as seen above).
The main interface to provide RazorEngine with templates is the `ITemplateManager` interface.	
You should either pick one of the available implementations or write your own.
See [TemplateManager and Caching documentation](http://antaris.github.io/RazorEngine/TemplateManager.html) for details.

## Temporary files

When `Debug` is false and the AppDomain is fully trusted, RazorEngine compiles the template assembly in memory and does not leave a temp folder. Partially trusted domains, and any host with `Debug` true, write a temp folder. `Debug` keeps source and PDBs so a debugger can step into them. RazorEngine tries hard to delete those files, but this is not always possible.
This is especially true if you run RazorEngine from the default `AppDomain`.
RazorEngine will warn you in this situation by writing to the stderr. 
One way to switch into a new AppDomain is to use the following snippet:

```csharp
static int Main(string[] args)
{
    if (AppDomain.CurrentDomain.IsDefaultAppDomain())
    {
        // RazorEngine cannot clean up from the default appdomain...
        Console.WriteLine("Switching to secound AppDomain, for RazorEngine...");
        AppDomainSetup adSetup = new AppDomainSetup();
        adSetup.ApplicationBase = AppDomain.CurrentDomain.SetupInformation.ApplicationBase;
        var current = AppDomain.CurrentDomain;
        // You only need to add strongnames when your appdomain is not a full trust environment.
        var strongNames = new StrongName[0];

        var domain = AppDomain.CreateDomain(
            "MyMainDomain", null,
            current.SetupInformation, new PermissionSet(PermissionState.Unrestricted),
            strongNames);
        var exitCode = domain.ExecuteAssembly(Assembly.GetExecutingAssembly().Location);
        // RazorEngine will cleanup. 
        AppDomain.Unload(domain);
        return exitCode;
    }
    // Continue with your code.
}
```

Depending on your scenario you probably need to edit it to your needs.
Note that you need to `Unload` the domain to trigger cleanup.

For the following scenario:

 * Your templates are limited in number.
 * You fully trust your templates.
 * You don't need any kind of debugging support (`Debug` stays false and the domain is fully trusted, so nothing is written to a temp folder).
 * Your templates do not change in runtime.

`config.DisableTempFileLocking` does not select in-memory compilation. In a fully trusted domain, `Debug` false already avoids locking files. In a partially trusted domain the assembly stays on disk even if the flag is set. `RazorEngineService` still rejects `Debug` together with `DisableTempFileLocking`.
To remove the RazorEngine warnings you can additionally use `config.CachingProvider = new DefaultCachingProvider(t => {})`.

See also https://github.com/Antaris/RazorEngine/issues/244 for more details.


## More

On the right side you can find links to advanced topics and additional [documentation](http://antaris.github.io/RazorEngine/).
You should definitely read "About Razor" and "Template basics".


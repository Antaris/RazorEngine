
# RazorEngine Isolation API

**Do not rely on `IsolatedRazorEngineService` to run untrusted templates.**

[Code Access Security is not a security boundary](https://learn.microsoft.com/en-us/dotnet/framework/misc/code-access-security). Microsoft deprecated it, does not enforce it on .NET Core / .NET 5+, and no longer treats it as a sandbox they will patch. Mono does not enforce it unless it was explicitly turned on. A partial-trust `AppDomain` can be escaped.

CVE-2021-46703 ([NVD](https://nvd.nist.gov/vuln/detail/CVE-2021-46703), [issue #585](https://github.com/Antaris/RazorEngine/issues/585)) is one such escape: a template could call public `RazorDynamicObject.Create(...)`, and `MarshalWrapper.GetResult` asserted an unrestricted `PermissionSet`, so the template could `Expression.Compile()` a delegate that ran with full trust. A partial-trust template still cannot compile a delegate through the wrapper. `Compile` and `System.Linq.Expressions` members are rejected before they are invoked. Only a member that has already passed that check is invoked, and only then does `InvokeAcceptedMember` (which is `SecuritySafeCritical`, because this assembly allows partially trusted callers and a transparent method cannot assert) assert an unrestricted permission set for that single call. A narrower assert does not work: .NET Framework records it on the anonymously hosted dynamic method created by `MethodInfo.Invoke`, and that stub's own demand then fails. **That is a mitigation, not a fix.** Other full-trust entry points remain, including `TypeLoader.CreateInstance` (it asserts unrestricted while compiling a constructor delegate, and a template can call it). Do not treat the mitigation as making isolation safe.

For untrusted templates, render **out of process** as a low-privilege operating-system user, or use a template language that does not compile to executable code ([Scriban](https://github.com/scriban/scriban), [Fluid](https://github.com/sebastienros/fluid)).

## What isolation actually does

`IsolatedRazorEngineService` runs compilation and execution in another `AppDomain`. That is useful for unloading generated assemblies. It is not, by itself, a sandbox.

`Create()` with no arguments now **fails closed**:

- if this runtime does not enforce Code Access Security, or
- if the domain is fully trusted (`AppDomain.IsFullyTrusted`).

On .NET Framework, `SecurityManager.SecurityEnabled` is always true, so that property alone cannot tell a sandbox from a normal domain. The fully-trusted check is what matters there.

Legitimate unload-only use (you trust the templates and only want a domain you can unload) opts in:

```csharp
var service = IsolatedRazorEngineService.Create(allowFullyTrustedAppDomain: true);
```

`Engine.IsolatedRazor` uses that opt-in. It is not a sandbox.

A caller-supplied domain that fails these checks is **not** unloaded. Only a domain this service created is unloaded when startup is refused.

To attempt a partial-trust domain, pass your own `IAppDomainFactory` or a `Func<AppDomain>`:

```csharp
public static AppDomain SandboxCreator()
{
    Evidence ev = new Evidence();
    ev.AddHostEvidence(new Zone(SecurityZone.Internet));
    PermissionSet permSet = SecurityManager.GetStandardSandbox(ev);
    // We have to load ourself with full trust
    StrongName razorEngineAssembly = typeof(RazorEngineService).Assembly.Evidence.GetHostEvidence<StrongName>();
    // We have to load Razor with full trust (so all methods are SecurityCritical)
    // This is because we apply AllowPartiallyTrustedCallers to RazorEngine, because
    // We need the untrusted (transparent) code to be able to inherit TemplateBase.
    // Because in the normal environment/appdomain we run as full trust and the Razor assembly has no security attributes
    // it will be completely SecurityCritical. 
    // This means we have to mark a lot of our members SecurityCritical (which is fine).
    // However in the sandbox domain we have partial trust and because razor has no Security attributes that means the
    // code will be transparent (this is where we get a lot of exceptions, because we now have different security attributes)
    // To work around this we give Razor full trust in the sandbox as well.
    StrongName razorAssembly = typeof(RazorTemplateEngine).Assembly.Evidence.GetHostEvidence<StrongName>();
    AppDomainSetup adSetup = new AppDomainSetup();
    adSetup.ApplicationBase = AppDomain.CurrentDomain.SetupInformation.ApplicationBase;
    AppDomain newDomain = AppDomain.CreateDomain("Sandbox", null, adSetup, permSet, razorEngineAssembly, razorAssembly);
    return newDomain;
}
```

You can use the above method like this to create an AppDomain with partial trust (internet security zone):

```csharp
public void IsolatedRazorEngineService_BadTemplate_InSandbox()
{
    using (var service = IsolatedRazorEngineService.Create(SandboxCreator))
    {
        string file = Path.Combine(Environment.CurrentDirectory, Path.GetRandomFileName());
                
        string template = @"
@using System.IO
@{
File.WriteAllText(""$file$"", ""BAD DATA"");
}".Replace("$file$", file.Replace("\\", "\\\\"));
        Assert.Throws<SecurityException>(() =>
        {
            service.RunCompile(template, "test");
        });

        Assert.IsFalse(File.Exists(file));
    }
}
```

As you can see this template will throw a `SecurityException` as there is no way for it
to write into a file of the local harddrive.

## SecurityException and MethodAccessException.

One important thing to understand is how .NET handles partial trust scenarios.
You should definitely read http://msdn.microsoft.com/en-us/library/vstudio/dd233102%28v=vs.100%29.aspx#additional .
However to give some RazorEngine specific hints/additions:

If your assembly is running with full trust all your code (types/members) will be SecurityCritical!
If you add your own assembly to the list of full trust assemblies the template is not able to use types within that assembly as model.
You can work around that by extracting the types to another assembly (with partial trust)
or work with the `AllowPartiallyTrustedCallers` attribute.

Another way is to use `dynamic` and wrap your instance in an `RazorDynamicObject`.
Of course you can also just remove your assembly from the full trust list if you dont need full trust within the sandbox.

## SerializationException

Whenever you are in an isolation scenario all your models need to traverse into another AppDomain, that means your model needs to be serializable!
When you call methods on your model and you use an MarshalByRef scenario all your parameters and return types must be serializable as well!

If you want to use a model instance which is not serializable you can use `dynamic` and wrap it in an `RazorDynamicObject` 
this should magically take care of everything for you.
The only thing not supported is to cast the model within the template in its type (all interfaces will work however).
You can even call methods with serializable parameters (return type must not be serializable).

## Configuration

RazorEngine provides an `IConfigCreator` interface to configure an `IsolatedRazorEngineService`.

```csharp
/// <summary>
/// A helper interface to get a custom configuration into a new AppDomain.
/// Classes inheriting this interface should be Serializable 
/// (and not inherit from MarshalByRefObject).
/// </summary>
public interface IConfigCreator
{
    /// <summary>
    /// Create a new configuration instance.
    /// This method should be executed in the new AppDomain.
    /// </summary>
    /// <returns></returns>
    ITemplateServiceConfiguration CreateConfiguration();
}

/// <summary>
/// A simple <see cref="IConfigCreator"/> implementation to configure the <see cref="Language"/> and the <see cref="Encoding"/>.
/// </summary>
[Serializable]
public class LanguageEncodingConfigCreator : IConfigCreator
{
    private Language language;
    private Encoding encoding;

    /// <summary>
    /// Initializes a new <see cref="LanguageEncodingConfigCreator"/> instance
    /// </summary>
    /// <param name="language"></param>
    /// <param name="encoding"></param>
    public LanguageEncodingConfigCreator(Language language = Language.CSharp, Encoding encoding = Encoding.Html)
    {
        this.language = language;
        this.encoding = encoding;
    }

    /// <summary>
    /// Create the configuration.
    /// </summary>
    /// <returns></returns>
    public ITemplateServiceConfiguration CreateConfiguration()
    {
        return new TemplateServiceConfiguration()
        {
            Language = language,
            EncodedStringFactory = RazorEngineService.GetEncodedStringFactory(encoding)
        };
    }
}
```

The only thing to mention here is that the implementation must be serializable but not inherit from `MarshalByRefObject`.
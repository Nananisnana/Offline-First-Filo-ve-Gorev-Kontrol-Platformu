using FleetControl.Host.Composition;
using FleetControl.SharedKernel.Modules;
using NetArchTest.Rules;

namespace FleetControl.Tests.Architecture;

/// <summary>
/// Plan bölüm 5.2'deki mimari kurallar. Bu testler modül sınırlarını ve katman yönünü korur;
/// sınırı delen bir değişiklik CI'da kırmızıya döner (NFR-5).
/// </summary>
public class ModuleBoundaryTests
{
    private static readonly string[] FrameworkAndDriverNamespaces =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.AspNetCore",
        "MQTTnet",
        "Npgsql",
    ];

    [Theory]
    [MemberData(nameof(Arch.ModuleNames), MemberType = typeof(Arch))]
    public void A1_bir_modul_baska_bir_module_bagimli_degildir(string module)
    {
        var others = Arch.ModuleAssemblies
            .Select(Arch.RootNamespace)
            .Where(n => n != module)
            .ToArray();

        var result = Types.InAssembly(Arch.ByName(module))
            .ShouldNot().HaveDependencyOnAny(others)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Arch.Explain(result));
    }

    [Theory]
    [MemberData(nameof(Arch.ModuleNames), MemberType = typeof(Arch))]
    public void A2_domain_cerceveye_ve_infrastructurea_bagimli_degildir(string module)
    {
        var result = Types.InAssembly(Arch.ByName(module))
            .That().ResideInNamespace($"{module}.Domain")
            .ShouldNot().HaveDependencyOnAny([.. FrameworkAndDriverNamespaces, $"{module}.Infrastructure"])
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Arch.Explain(result));
    }

    [Theory]
    [MemberData(nameof(Arch.ModuleNames), MemberType = typeof(Arch))]
    public void A3_controllerlar_infrastructurea_bagimli_degildir(string module)
    {
        var result = Types.InAssembly(Arch.ByName(module))
            .That().ResideInNamespace($"{module}.Controllers")
            .ShouldNot().HaveDependencyOn($"{module}.Infrastructure")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Arch.Explain(result));
    }

    [Theory]
    [MemberData(nameof(Arch.ModuleNames), MemberType = typeof(Arch))]
    public void A4_domain_ve_infrastructure_tipleri_internaldir(string module)
    {
        var result = Types.InAssembly(Arch.ByName(module))
            .That().ResideInNamespace($"{module}.Domain")
            .Or().ResideInNamespace($"{module}.Infrastructure")
            .Should().NotBePublic()
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Arch.Explain(result));
    }

    [Fact]
    public void A5_contracts_yalniz_sharedkernele_bagimlidir()
    {
        var result = Types.InAssembly(Arch.ContractsAssembly)
            .ShouldNot().HaveDependencyOnAny([
                "FleetControl.Modules",
                "FleetControl.Host",
                .. FrameworkAndDriverNamespaces,
            ])
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Arch.Explain(result));

        var referenced = Arch.ContractsAssembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => n.StartsWith("FleetControl.", StringComparison.Ordinal));
        referenced.ShouldBe(["FleetControl.SharedKernel"]);
    }

    // --- Kuralların boşa çalışmadığını gösteren pozitif kontroller ---

    [Fact]
    public void Kontrol_host_butun_modullere_bagimlidir_yani_bagimlilik_denetimi_calisiyor()
    {
        var hostTypes = Types.InAssembly(typeof(ModuleCatalog).Assembly)
            .That().HaveName(nameof(ModuleCatalog));

        foreach (var module in Arch.ModuleAssemblies.Select(Arch.RootNamespace))
            hostTypes.Should().HaveDependencyOn(module).GetResult().IsSuccessful.ShouldBeTrue(module);
    }

    [Theory]
    [MemberData(nameof(Arch.ModuleNames), MemberType = typeof(Arch))]
    public void Her_modulun_tek_bir_public_IModule_gerceklemesi_vardir(string module)
    {
        var modules = Arch.ByName(module).GetExportedTypes()
            .Where(t => typeof(IModule).IsAssignableFrom(t))
            .ToList();

        modules.Count.ShouldBe(1);
        modules[0].Name.ShouldEndWith("Module");
    }

    [Fact]
    public void Katalog_alti_modulu_ve_benzersiz_sema_adlarini_icerir()
    {
        ModuleCatalog.All.Count.ShouldBe(6);
        ModuleCatalog.All.Select(m => m.Name).ShouldBeUnique();
    }
}

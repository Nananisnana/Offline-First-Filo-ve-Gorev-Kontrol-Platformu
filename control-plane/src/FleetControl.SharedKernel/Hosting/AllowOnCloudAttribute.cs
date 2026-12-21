namespace FleetControl.SharedKernel.Hosting;

/// <summary>
/// MODE=cloud örneği salt okunurdur: Host'taki filtre GET dışındaki <c>/api</c> isteklerini 409 ile reddeder.
/// Bu öznitelik o kuralın bilinçli istisnalarını işaretler (giriş, saha örneğinden gelen senkron toplusu).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = false)]
public sealed class AllowOnCloudAttribute : Attribute;

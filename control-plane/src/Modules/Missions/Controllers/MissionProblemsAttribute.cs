using FleetControl.Modules.Missions.Application;
using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.EventStore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Missions.Controllers;

/// <summary>
/// Alan hatalarını <c>ProblemDetails</c>'e çevirir (plan 6.2 hata yönetimi): geçersiz durum geçişi ve
/// eşzamanlı değişiklik → 409, bulunamadı → 404, geçersiz veri → 400.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class MissionProblemsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        var (status, title) = context.Exception switch
        {
            InvalidMissionTransitionException => (409, "Geçersiz durum geçişi"),
            VehicleNotEligibleException => (409, "Araç görev yürütemez"),
            ConcurrencyException => (409, "Görev bu arada değişti; yeniden deneyin"),
            MissionNotFoundException => (404, "Görev bulunamadı"),
            MissionValidationException => (400, "Geçersiz görev"),
            _ => (0, string.Empty),
        };
        if (status == 0) return;

        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateProblemDetails(context.HttpContext, status, title, detail: context.Exception.Message);
        if (context.Exception is InvalidMissionTransitionException invalid)
        {
            problem.Extensions["state"] = invalid.From.ToWire();
            problem.Extensions["operation"] = invalid.Operation;
        }

        context.Result = new ObjectResult(problem) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}

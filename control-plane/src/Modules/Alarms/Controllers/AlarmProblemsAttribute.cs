using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.EventStore;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Alarms.Controllers;

/// <summary>
/// Alan hatalarını <c>ProblemDetails</c>'e çevirir: doğrulama → 400 (alan adıyla hata listesi), bulunamadı → 404,
/// aynı kimlik / geçersiz durum / eşzamanlı değişiklik → 409.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class AlarmProblemsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        if (context.Exception is ValidationException validation)
        {
            var errors = new Dictionary<string, string[]>();
            foreach (var group in validation.Errors.GroupBy(e => JsonName(e.PropertyName)))
                errors[group.Key] = group.Select(e => e.ErrorMessage).ToArray();
            var problem = factory.CreateValidationProblemDetails(context.HttpContext,
                new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary(), 400, "Geçersiz kural");
            foreach (var (key, messages) in errors) problem.Errors[key] = messages;
            context.Result = new ObjectResult(problem) { StatusCode = 400 };
            context.ExceptionHandled = true;
            return;
        }

        var (status, title) = context.Exception switch
        {
            RuleNotFoundException => (404, "Kural bulunamadı"),
            AlarmNotFoundException => (404, "Alarm bulunamadı"),
            RuleAlreadyExistsException => (409, "Kural zaten var"),
            InvalidAlarmTransitionException => (409, "Geçersiz durum geçişi"),
            ConcurrencyException => (409, "Alarm bu arada değişti; yeniden deneyin"),
            _ => (0, string.Empty),
        };
        if (status == 0) return;

        var details = factory.CreateProblemDetails(context.HttpContext, status, title, detail: context.Exception.Message);
        if (context.Exception is InvalidAlarmTransitionException invalid)
        {
            details.Extensions["state"] = invalid.From.ToWire();
            details.Extensions["operation"] = invalid.Operation;
        }

        context.Result = new ObjectResult(details) { StatusCode = status };
        context.ExceptionHandled = true;
    }

    /// <summary>FluentValidation özellik yolu (<c>Actions[0].Action</c>) → JSON adı (<c>actions[0].action</c>).</summary>
    private static string JsonName(string propertyPath) =>
        string.Join('.', propertyPath.Split('.').Select(p => p.Length == 0 ? p : char.ToLowerInvariant(p[0]) + p[1..]));
}

namespace FleetControl.SharedKernel.Diagnostics;

/// <summary>
/// İsteğin <c>correlationId</c>'si (Host'taki ara katman üretir). Olay kaydının <c>metadata</c>'sına ve
/// denetim kaydına yazılır; böylece bir HTTP isteği, ürettiği olaylar ve log satırları birbirine bağlanır.
/// </summary>
public interface ICorrelationContext
{
    string? CorrelationId { get; }
}

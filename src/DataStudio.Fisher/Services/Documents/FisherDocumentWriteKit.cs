using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using DataStudio.Fisher.Services.Documents;
using DataStudio.StoreKit.Services.Documents;

namespace DataStudio.Fisher.Services;

internal static partial class FisherKitServices
{
    /// <summary>The documents' writes: the kit's <c>IDocumentWriteService</c> over Fisher's own diagnostics writer. Scoped, as the gate and the reads it stands on are.</summary>
    static partial void AddDocumentWrites(IServiceCollection services) =>
        services.TryAddScoped<IDocumentWriteService, FisherDocumentWriteService>();
}

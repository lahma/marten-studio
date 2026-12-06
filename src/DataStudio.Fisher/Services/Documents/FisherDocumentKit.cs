using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using DataStudio.StoreKit.Services.Documents;

namespace DataStudio.Fisher.Services;

internal static partial class FisherKitServices
{
    /// <summary>The documents' reads: <see cref="IDocumentDataService" />. <c>IDocumentColumnSource</c> is not registered: it is the answer of each collection's table (<c>FisherCollection</c>), made per read.</summary>
    static partial void AddDocuments(IServiceCollection services) => services.TryAddScoped<IDocumentDataService, Documents.FisherDocumentDataService>();
}

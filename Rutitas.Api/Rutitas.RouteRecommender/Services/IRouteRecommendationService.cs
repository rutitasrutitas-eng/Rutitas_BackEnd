using Rutitas.RouteRecommender.Models;

namespace Rutitas.RouteRecommender.Services;

public interface IRouteRecommendationService
{
    RecommendationResponse Recommend(RecommendationRequest request, IReadOnlyCollection<TripCandidate> candidates);
}

namespace FunMasters.Shared.DTOs;

[Serializable]
public class RatingModel
{
    public UserRatingDto Rating { get; set; } = null!;
    public ReviewFormModel Form { get; set; } = new();

    public RatingModel() { }

    public RatingModel(UserRatingDto rating)
    {
        Rating = rating;
        Form = ReviewFormModel.ForTitle(rating.Status, rating.ActiveAtUtc, rating.FinishedAtUtc);
        Form.LoadVerdict(rating.DecimalScore, rating.Comment, rating.PlaytimeForeverMinutes, rating.Playtime2WeeksMinutes);
    }
}

using CoachHoopsAI.Api.Authorization;
using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.Rules;
using CoachHoopsAI.Infrastructure.AI;
using CoachHoopsAI.Infrastructure.CompetitionFeeds;
using CoachHoopsAI.Persistence;
using CoachHoopsAI.Persistence.Repositories;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);


var cs = builder.Configuration.GetConnectionString("CoachHoopsAI");
if (string.IsNullOrWhiteSpace(cs))
    throw new InvalidOperationException("Missing connection string: ConnectionStrings:CoachHoopsAI");

builder.Services.AddDbContext<CoachHoopsAIDbContext>(opt => opt.UseSqlServer(cs));

builder.Services.AddControllers();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// Validators
builder.Services.AddScoped<IValidator<AnalyzeGameRequest>, AnalyzeGameRequestValidator>();
builder.Services.AddScoped<IValidator<TeamStatsDto>, TeamStatsDtoValidator>();
builder.Services.AddScoped<IValidator<GameFormatDto>, GameFormatDtoValidator>();
builder.Services.AddScoped<IValidator<GameTimingDto>, GameTimingDtoValidator>();
builder.Services.AddScoped<IValidator<GameSessionRequest>, GameSessionRequestValidator>();

// Domain
builder.Services.AddSingleton<IStatRulesEngine, StatRulesEngine>();

// Application
builder.Services.AddScoped<IGameAnalysisService, CoachHoopsAI.Application.Services.GameAnalysisService>();

builder.Services.Configure<RulesProfilesOptions>(builder.Configuration.GetSection("RulesProfiles"));
builder.Services.AddSingleton<IRulesProfileProvider, RulesProfileProvider>();

builder.Services.AddScoped<IAnalysisRepository, AnalysisRepository>();
builder.Services.AddScoped<IAnalysisHistoryService, AnalysisHistoryService>();

// Game sessions (M4A)
builder.Services.AddScoped<IGameSessionRepository, GameSessionRepository>();
builder.Services.AddScoped<IGameSessionService, GameSessionService>();

// Game checkpoints (M4B)
builder.Services.AddScoped<IValidator<CheckpointTeamStatsDto>, CheckpointTeamStatsDtoValidator>();
builder.Services.AddScoped<IValidator<GameCheckpointRequest>, GameCheckpointRequestValidator>();
builder.Services.AddScoped<IValidator<CreateGameCheckpointRequest>, CreateGameCheckpointRequestValidator>();
builder.Services.AddScoped<IValidator<CorrectGameCheckpointRequest>, CorrectGameCheckpointRequestValidator>();
builder.Services.AddScoped<IGameCheckpointRepository, GameCheckpointRepository>();
builder.Services.AddScoped<IGameCheckpointService, GameCheckpointService>();

// Game review (M4C) - read-only, no new persistence
builder.Services.AddScoped<IGameReviewService, GameReviewService>();

// Staff review - checkpoint verification (on IGameCheckpointService) and observations
builder.Services.AddScoped<IValidator<CheckpointVerificationRequest>, CheckpointVerificationRequestValidator>();
builder.Services.AddScoped<IValidator<GameObservationRequest>, GameObservationRequestValidator>();
builder.Services.AddScoped<IGameObservationRepository, GameObservationRepository>();
builder.Services.AddScoped<IGameObservationService, GameObservationService>();

// Guided stretch review - saved drafts, one shared draft per game and checkpoint pair
builder.Services.AddScoped<IValidator<StretchReviewSaveRequest>, StretchReviewSaveRequestValidator>();
builder.Services.AddScoped<IStretchReviewRepository, StretchReviewRepository>();
builder.Services.AddScoped<IStretchReviewService, StretchReviewService>();

// Post-game summary - one saved summary per game, written from the checkpoints with fixed rules
builder.Services.AddScoped<IValidator<GameSummarySaveRequest>, GameSummarySaveRequestValidator>();
builder.Services.AddScoped<IGameSummaryRepository, GameSummaryRepository>();
builder.Services.AddScoped<IGameSummaryService, GameSummaryService>();

// Owner access (back office). Only endpoints that ask for the Owner policy use it; every
// other endpoint is unchanged. No owners configured = every owner endpoint answers 401.
builder.Services.Configure<OwnerAccessOptions>(builder.Configuration.GetSection(OwnerAccess.SectionName));
builder.Services.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, OwnerKeyAuthenticationHandler>(OwnerAccess.Scheme, null);
builder.Services.AddAuthorization(options => options.AddPolicy(OwnerAccess.Policy, policy => policy
    .AddAuthenticationSchemes(OwnerAccess.Scheme)
    .RequireAuthenticatedUser()
    .RequireRole(OwnerAccess.Role)));

// Competition feeds - owner-managed mappings to providers configured on the server
builder.Services.AddOptions<CompetitionFeedsOptions>()
    .Bind(builder.Configuration.GetSection(CompetitionFeedsOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<CompetitionFeedsOptions>, CompetitionFeedsOptionsValidator>();
builder.Services.AddSingleton<ICompetitionFeedProviderCatalog, ConfiguredFeedProviderCatalog>();
builder.Services.AddScoped<IValidator<CompetitionFeedMappingRequest>, CompetitionFeedMappingRequestValidator>();
builder.Services.AddScoped<IValidator<CompetitionFeedEnabledRequest>, CompetitionFeedEnabledRequestValidator>();
builder.Services.AddScoped<ICompetitionFeedMappingRepository, CompetitionFeedMappingRepository>();
builder.Services.AddScoped<ICompetitionFeedMappingService, CompetitionFeedMappingService>();

// Read-only fixture preview. The provider's endpoint and key come from the configuration
// only; redirects are never followed, so the key is only ever sent to the configured host.
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<FeedRateLimitGate>();
builder.Services.AddHttpClient<IFeedFixtureClient, CoachHoopsAI.Infrastructure.CompetitionFeeds.BallDontLie.BallDontLieClient>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(10);
        client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers();
builder.Services.AddScoped<ICompetitionFeedPreviewService, CompetitionFeedPreviewService>();

//OpenAI Client
builder.Services.Configure<OpenAiOptions>(builder.Configuration.GetSection("OpenAI"));
var aiProvider = builder.Configuration["Ai:Provider"]?.Trim();

// Toggle AI provider
if (string.Equals(aiProvider, "OpenAI", StringComparison.OrdinalIgnoreCase))
{
    // HttpClient for OpenAI
    builder.Services.AddHttpClient<ILlmSuggestionClient, OpenAiSuggestionClientHttp>();
}
else
{
    // Use fake AI client
    builder.Services.AddScoped<ILlmSuggestionClient, FakeSuggestionClient>();
}

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// Owner routes never return exception details. In Development the developer exception page
// would otherwise answer an unhandled exception with the request's headers, including the
// owner key ("Authorization: OwnerKey ..."). This handler catches first and returns a plain
// 500; the exception is still logged (without headers).
app.UseWhen(context => context.Request.Path.StartsWithSegments(OwnerAccess.RoutePrefix), owner =>
    owner.UseExceptionHandler(new ExceptionHandlerOptions
    {
        ExceptionHandler = context => context.Response.WriteAsJsonAsync(
            new Microsoft.AspNetCore.Mvc.ProblemDetails
            {
                Title = "The owner request failed.",
                Detail = "The server could not complete the request. Nothing in this response describes the request.",
                Status = StatusCodes.Status500InternalServerError
            },
            options: null, contentType: "application/problem+json")
    }));

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

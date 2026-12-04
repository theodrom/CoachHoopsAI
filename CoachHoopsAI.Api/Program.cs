using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Domain.Rules;
using CoachHoopsAI.Infrastructure.AI;
using CoachHoopsAI.Persistence;
using CoachHoopsAI.Persistence.Repositories;
using FluentValidation;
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

app.UseAuthorization();

app.MapControllers();

app.Run();

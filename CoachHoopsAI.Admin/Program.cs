using CoachHoopsAI.Admin.Components;
using CoachHoopsAI.Admin.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Typed API client targeting CoachHoopsAI.Api. Base URL is configured per environment.
var apiBaseUrl = builder.Configuration["CoachHoopsAIApi:BaseUrl"]
    ?? throw new InvalidOperationException("Missing configuration: CoachHoopsAIApi:BaseUrl");

void ConfigureApiClient(HttpClient client)
{
    client.BaseAddress = new Uri(apiBaseUrl.EndsWith('/') ? apiBaseUrl : apiBaseUrl + "/");
    client.Timeout = TimeSpan.FromSeconds(30);
}

builder.Services.AddHttpClient<IAnalysisApiClient, AnalysisApiClient>(ConfigureApiClient);
builder.Services.AddHttpClient<IGameSessionApiClient, GameSessionApiClient>(ConfigureApiClient);
builder.Services.AddHttpClient<IGameCheckpointApiClient, GameCheckpointApiClient>(ConfigureApiClient);
builder.Services.AddHttpClient<IGameReviewApiClient, GameReviewApiClient>(ConfigureApiClient);
builder.Services.AddHttpClient<IGameObservationApiClient, GameObservationApiClient>(ConfigureApiClient);
builder.Services.AddHttpClient<IStretchReviewApiClient, StretchReviewApiClient>(ConfigureApiClient);
builder.Services.AddHttpClient<IGameSummaryApiClient, GameSummaryApiClient>(ConfigureApiClient);

// Owner back office: the owner key is held per circuit on the server (OwnerSession) and
// sent to the API by this client only; the API authorizes every owner request.
builder.Services.AddScoped<OwnerSession>();
builder.Services.AddHttpClient<ICompetitionFeedsApiClient, CompetitionFeedsApiClient>(ConfigureApiClient);

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

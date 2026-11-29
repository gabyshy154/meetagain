using System.Security.Claims;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Google.Cloud.Firestore;
using MeetAgain.Server.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// ------------------------------------------------------
// Firebase settings
// AWS:    base64 of the service-account JSON in FIREBASE_CREDENTIALS_B64
// Laptop: file named by Firebase:CredentialsFile (appsettings.json)
// The credentials live ONLY on this API server, never on the web server.
// ------------------------------------------------------
var credentialsB64  = Environment.GetEnvironmentVariable("FIREBASE_CREDENTIALS_B64");
var credentialsJson = !string.IsNullOrWhiteSpace(credentialsB64)
    ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(credentialsB64.Trim()))
    : Environment.GetEnvironmentVariable("FIREBASE_CREDENTIALS");
var credentialsPath = builder.Configuration["Firebase:CredentialsFile"];
var projectId       = builder.Configuration["Firebase:ProjectId"];

if (string.IsNullOrWhiteSpace(credentialsJson) && string.IsNullOrWhiteSpace(credentialsPath))
    throw new Exception("Set FIREBASE_CREDENTIALS_B64 or Firebase:CredentialsFile");
if (string.IsNullOrWhiteSpace(projectId))
    throw new Exception("Missing Firebase:ProjectId");

GoogleCredential googleCred;
if (!string.IsNullOrWhiteSpace(credentialsJson))
{
    googleCred = GoogleCredential.FromJson(credentialsJson);
}
else
{
    using var stream = new FileStream(credentialsPath!, FileMode.Open, FileAccess.Read);
    googleCred = GoogleCredential.FromStream(stream);
}
googleCred = googleCred.CreateScoped("https://www.googleapis.com/auth/cloud-platform");

if (FirebaseApp.DefaultInstance == null)
{
    FirebaseApp.Create(new AppOptions { Credential = googleCred });
}

var firestoreDb = new FirestoreDbBuilder
{
    ProjectId  = projectId,
    Credential = googleCred
}.Build();

builder.Services.AddSingleton(firestoreDb);

// ------------------------------------------------------
// Authentication: every request must carry the user's Firebase ID token
// (Authorization: Bearer <token>). Google's signing keys are downloaded automatically.
// ------------------------------------------------------
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = $"https://securetoken.google.com/{projectId}";
        options.MapInboundClaims = false;   // keep the original claim names (sub, user_id, email)
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer   = true,
            ValidIssuer      = $"https://securetoken.google.com/{projectId}",
            ValidateAudience = true,
            ValidAudience    = projectId,
            ValidateLifetime = true
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();

// ------------------------------------------------------
// NEW – CORS: lets BROWSER apps on other origins call this API.
// Only the origins listed in Cors:AllowedOrigins are allowed. With none configured, no browser
// origin is allowed (the Blazor web server calls the API server-to-server and doesn't need CORS).
//   Laptop test:  export Cors__AllowedOrigins__0=http://localhost:3000
//   AWS:          environment property Cors__AllowedOrigins__0 = https://your-other-app.example.com
// ------------------------------------------------------
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                     ?? Array.Empty<string>();
builder.Services.AddCors(options =>
    options.AddPolicy("Clients", policy =>
        policy.WithOrigins(allowedOrigins)
              .WithHeaders("Authorization", "Content-Type")
              .WithMethods("GET", "POST", "PUT", "DELETE")));

// ------------------------------------------------------
// Business logic (moved over from the web app)
// ------------------------------------------------------
builder.Services.AddScoped<CurrentUserAccessor>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<FirestoreService>();
builder.Services.AddScoped<FriendService>();
builder.Services.AddScoped<GroupService>();
builder.Services.AddScoped<MeetupService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<AvailabilityService>();

var app = builder.Build();

app.UseCors("Clients");          // NEW – must come before authentication/authorization
app.UseAuthentication();
app.UseAuthorization();

// Open endpoint for checking that the server is up
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

// Elastic Beanstalk / load balancer health checks hit "/" by default
app.MapGet("/", () => Results.Ok(new { service = "MeetAgain.Api", status = "ok" })).AllowAnonymous();

// Smoke test for token validation: returns the signed-in user's id
app.MapGet("/api/me", (ClaimsPrincipal user) => Results.Ok(new { uid = user.GetUid() }))
   .RequireAuthorization();

// Every controller endpoint requires a signed-in user
app.MapControllers().RequireAuthorization();

app.Run();

public static class ClaimsExtensions
{
    /// <summary>The Firebase user id of the caller (the same value the web app uses today).</summary>
    public static string GetUid(this ClaimsPrincipal user) =>
        user.FindFirst("user_id")?.Value
        ?? user.FindFirst("sub")?.Value
        ?? throw new UnauthorizedAccessException("No user id in token.");
}

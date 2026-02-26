using CollabIDE.Server.Hubs;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddOpenApi();

// SignalR servisini ekle
builder.Services.AddSignalR();

// CORS Ayarları - Geliştirme aşamasında tüm yerel bağlantılara izin ver
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.SetIsOriginAllowed(_ => true)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials(); 
    });
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// CORS politikasını uygula
app.UseCors("AllowAll");

// EditorHub endpoint'ini map et
app.MapHub<EditorHub>("/editorhub");

// Basit bir test endpoint'i
app.MapGet("/", () => "CollabIDE Server is running...");

app.Run();

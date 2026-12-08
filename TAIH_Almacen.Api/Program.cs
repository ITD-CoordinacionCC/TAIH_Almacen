using TAIH_Almacen.Api.Presenters;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddPresenters();

var app = builder.Build();
app.MapControllers();
app.Run();

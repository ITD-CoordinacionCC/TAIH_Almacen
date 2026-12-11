using System.Reflection;
using System.Text.Json;

namespace TAIH_Almacen.Web;

public static class Campo
{
    public static object Describir(Type tipo, int profundidad=0)
    {
        if(profundidad>=5 || tipo==typeof(JsonElement)) return new { clase="json" };
        tipo=Nullable.GetUnderlyingType(tipo) ?? tipo;
        if(tipo.IsEnum) return new { clase="enum", opciones=Enum.GetNames(tipo), valores=Enum.GetValues(tipo).Cast<object>().Select(Convert.ToInt64) };
        if(tipo==typeof(bool)) return new { clase="checkbox" };
        if(tipo==typeof(DateOnly)) return new { clase="date" };
        if(tipo==typeof(DateTimeOffset) || tipo==typeof(DateTime)) return new { clase="datetime-local" };
        if(tipo.IsPrimitive || tipo==typeof(decimal)) return new { clase="number" };
        if(tipo==typeof(string) || tipo==typeof(Guid) || tipo==typeof(TimeOnly)) return new { clase="text" };
        if(tipo.IsArray) return new { clase="lista", elemento=Describir(tipo.GetElementType()!,profundidad+1) };
        if(tipo.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(tipo))
            return new { clase="lista", elemento=Describir(tipo.GetGenericArguments()[0],profundidad+1) };
        var nulls=new NullabilityInfoContext();
        return new { clase="objeto", campos=tipo.GetProperties().Where(p=>p.CanRead).Select(p=>new {
            nombre=JsonNamingPolicy.CamelCase.ConvertName(p.Name), tipo=Describir(p.PropertyType,profundidad+1),
            obligatorio=nulls.Create(p).ReadState==NullabilityState.NotNull }) };
    }
}

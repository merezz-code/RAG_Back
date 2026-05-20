using Microsoft.OpenApi;

using Swashbuckle.AspNetCore.SwaggerGen;

public class AddUserIdHeaderFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.Parameters == null)
            operation.Parameters = new List<IOpenApiParameter>(); // ✅ IOpenApiParameter

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = "X-User-Id",
            In = ParameterLocation.Header,
            Required = false,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String
            },
            Description = "User identifier (injecté automatiquement par le Gateway en production)"
        });
    }
}
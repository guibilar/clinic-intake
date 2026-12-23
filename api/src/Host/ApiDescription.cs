using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ClinicIntake.Host;

/// <summary>
/// The OpenAPI document in <c>contracts/openapi.json</c>. A test keeps that file current, and the types of the web
/// client are generated from it.
/// </summary>
internal static class ApiDescription
{
    public static void AddApiDescription(this IServiceCollection services) => services.AddOpenApi(options =>
    {
        // The strict JSON options have their own text converter, which the generator does not know.
        options.AddSchemaTransformer((schema, context, _) =>
        {
            if (context.JsonTypeInfo.Type == typeof(string))
            {
                schema.Type = JsonSchemaType.String;
            }
            return Task.CompletedTask;
        });
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo { Title = "Clinic Intake", Version = "v1" };
            document.Servers?.Clear();
            document.Paths.Remove("/api/diagnostics/error");
            DescribeAnswers(document);
            return Task.CompletedTask;
        });
    });

    /// <summary>
    /// The generator cannot see through the strict JSON converters of the form engine, so these few types are described
    /// here. A test compares them with a real response.
    /// </summary>
    private static void DescribeAnswers(OpenApiDocument document)
    {
        var schemas = document.Components!.Schemas!;
        schemas["Coding"] = Object(["code"], new()
        {
            ["system"] = Text(),
            ["code"] = Text(),
            ["display"] = Text(),
        });
        schemas["Answer"] = Object([], new()
        {
            ["valueBoolean"] = new OpenApiSchema { Type = JsonSchemaType.Boolean },
            ["valueInteger"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
            ["valueDecimal"] = new OpenApiSchema { Type = JsonSchemaType.Number },
            ["valueDate"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "date" },
            ["valueString"] = Text(),
            ["valueCoding"] = Reference("Coding"),
        }, "Exactly one value.");
        schemas["ResponseItem"] = Object(["linkId"], new()
        {
            ["linkId"] = Text(),
            ["item"] = ListOf("ResponseItem"),
            ["answer"] = ListOf("Answer"),
        }, "One item of a FHIR R4 QuestionnaireResponse.");
        schemas.Remove("IReadOnlyListOfResponseItem");
        // Null values are left out of the JSON.
        SetOptional("WorkspaceResponse", "expiresAt", Time());
        SetOptional("ResponseView", "submittedAt", Time());
        SetOptional("AdminForm", "activeVersion", Integer());
        SetOptional("AdminSection", "latestVersion", Integer());
        SetOptional("FormVersionSummary", "publishedBy", Text());
        SetOptional("SectionVersionSummary", "publishedBy", Text());
        SetOptional("PageOfAuditEntryView", "next", Text());
        SetOptional("AuditEntryView", "staffName", Text());
        SetOptional("AuditEntryView", "traceId", Text());
        SetOptional("PageOfResponseSummary", "next", Text());
        SetOptional("PageOfDeliveryView", "next", Text());
        SetOptional("DeliveryView", "nextAttemptAt", Time());
        SetOptional("DeliveryView", "deliveredAt", Time());
        SetOptional("DeliveryView", "lastErrorCode", Text());
        SetOptional("DeliveryView", "externalId", Text());
        foreach (var name in new[] { "ResponseSummary", "ClinicResponse" })
        {
            SetOptional(name, "reviewedAt", Time());
            SetOptional(name, "reviewedBy", Text());
        }
        schemas["Flag"] = Object(["linkId", "severity", "message"], new()
        {
            ["linkId"] = Text(),
            ["severity"] = Text(),
            ["message"] = Text(),
        }, "The severity is \"important\" or \"info\".");
        ((OpenApiSchema)schemas["ClinicResponse"]).Properties!["flags"] = ListOf("Flag");
        schemas.Remove("IReadOnlyListOfFlag");
        schemas["DefinitionError"] = Object(["code"], new() { ["code"] = Text(), ["linkId"] = Text() });
        ((OpenApiSchema)schemas["DraftCheck"]).Properties!["errors"] = ListOf("DefinitionError");
        schemas.Remove("IReadOnlyListOfDefinitionError");
        schemas["LookupResult"] = Object(["system", "code", "display"], new()
        {
            ["system"] = Text(),
            ["code"] = Text(),
            ["display"] = Text(),
        }, "As an answer, it is a FHIR coding with the same fields.");
        ((OpenApiSchema)schemas["LookupResults"]).Properties!["results"] = ListOf("LookupResult");
        schemas.Remove("IReadOnlyListOfLookupResult");
        schemas["ClientError"] = Object(["code"], new()
        {
            ["code"] = Text(),
            ["componentType"] = Text(),
            ["traceId"] = Text(),
        }, "Codes: uncaught, save_failed, unknown_type.");
        schemas["ClientVital"] = Object(["name", "value"], new()
        {
            ["name"] = Text(),
            ["value"] = new OpenApiSchema { Type = JsonSchemaType.Number },
        }, "Names: LCP, INP, CLS.");
        ((OpenApiSchema)schemas["ClientReport"]).Properties!["errors"] = ListOf("ClientError");
        ((OpenApiSchema)schemas["ClientReport"]).Properties!["vitals"] = ListOf("ClientVital");
        schemas.Remove("IReadOnlyListOfClientError");
        schemas.Remove("IReadOnlyListOfClientVital");
        schemas["IntegrationState"] = Object(["name"], new() { ["name"] = Text(), ["simulatorMode"] = Text() },
            "Without a simulator, there is no mode.");
        ((OpenApiSchema)schemas["IntegrationsState"]).Properties!["services"] = ListOf("IntegrationState");
        schemas.Remove("IReadOnlyListOfIntegrationState");
        ((OpenApiSchema)schemas["DraftContent"]).Properties!["item"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Array,
            Description = "Items as in form-definition.schema.json, or references to shared sections. Can be incomplete.",
            Items = new OpenApiSchema(),
        };
        schemas.Remove("JsonArray");
        var version = (OpenApiMediaType)document.Paths["/api/form-versions/{id}"].Operations![HttpMethod.Get]
            .Responses!["200"].Content!["application/json"];
        version.Schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Description = "A FHIR R4 Questionnaire as in form-definition.schema.json, without the flag rules.",
        };
        var export = (OpenApiMediaType)document.Paths["/api/clinic/responses/{id}/fhir"].Operations![HttpMethod.Get]
            .Responses!["200"].Content!["application/fhir+json"];
        export.Schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Description = "A FHIR R4 QuestionnaireResponse.",
        };
        // Each endpoint can also fail in a general way, such as 400, 403, or 503.
        foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations!.Values))
        {
            operation.Responses!["default"] = new OpenApiResponse
            {
                Description = "Any other problem",
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/problem+json"] = new OpenApiMediaType { Schema = Reference("ProblemDetails") },
                },
            };
        }
        foreach (var name in new[] { "AnswersRequest", "ResponseView", "ClinicResponse" })
        {
            ((OpenApiSchema)schemas[name]).Properties!["answers"] = ListOf("ResponseItem");
        }
        ((OpenApiSchema)schemas["ProblemDetails"]).Properties = new Dictionary<string, IOpenApiSchema>
        {
            ["type"] = Text(),
            ["title"] = Text(),
            ["status"] = Integer(),
            ["code"] = Text(),
            ["traceId"] = Text(),
            ["errors"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = Object(["code"], new() { ["code"] = Text(), ["linkId"] = Text(), ["formId"] = Text() }),
            },
        };

        void SetOptional(string name, string property, OpenApiSchema type)
        {
            var schema = (OpenApiSchema)schemas[name];
            schema.Required!.Remove(property);
            schema.Properties![property] = type;
        }
        OpenApiSchema Integer() => new() { Type = JsonSchemaType.Integer };
        OpenApiSchema Time() => new() { Type = JsonSchemaType.String, Format = "date-time" };
        OpenApiSchema Text() => new() { Type = JsonSchemaType.String };
        IOpenApiSchema Reference(string name) => new OpenApiSchemaReference(name, document);
        OpenApiSchema ListOf(string name) => new() { Type = JsonSchemaType.Array, Items = Reference(name) };
        OpenApiSchema Object(
            HashSet<string> required, Dictionary<string, IOpenApiSchema> properties, string? description = null) => new()
            {
                Type = JsonSchemaType.Object,
                Required = required,
                Properties = properties,
                Description = description,
            };
    }
}

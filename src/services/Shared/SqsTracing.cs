using System.Diagnostics;
using Amazon.SQS.Model;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Pipeline.Tracing
{
    // Compartilhado por link entre os serviços: propaga o contexto W3C (traceparent) pelas mensagens SQS.
    internal static class SqsTracing
    {
        public const string SourceName = "DeveloperMetrics.Pipeline";
        public const string TraceParentAttribute = "traceparent";

        public static readonly ActivitySource Source = new(SourceName);
        public static readonly List<string> AttributeNames = [TraceParentAttribute];

        public static Activity? StartConsumer(string name, Message message)
        {
            ActivityContext parent = default;
            if (message.MessageAttributes != null
                && message.MessageAttributes.TryGetValue(TraceParentAttribute, out var value)
                && ActivityContext.TryParse(value.StringValue, null, out var context))
            {
                parent = context;
            }

            return Source.StartActivity(name, ActivityKind.Consumer, parent);
        }

        public static Dictionary<string, MessageAttributeValue> CurrentContext()
        {
            var attributes = new Dictionary<string, MessageAttributeValue>();
            if (Activity.Current?.Id is { } id)
                attributes[TraceParentAttribute] = new MessageAttributeValue { DataType = "String", StringValue = id };
            return attributes;
        }

        public static TracerProviderBuilder AddPipelineSource(this TracerProviderBuilder builder) =>
            builder.AddSource(SourceName);
    }
}

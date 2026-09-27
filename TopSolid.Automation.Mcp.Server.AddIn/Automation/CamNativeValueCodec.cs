using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TopSolid.Kernel.Automating;

namespace TopSolid.Automation.CamInterop
{
    // Fixed DTO types only. Never accept CLR type names from a pipe/client.
    internal static class CamNativeValueCodec
    {
        private static JsonSerializer Serializer() => JsonSerializer.Create(new JsonSerializerSettings {
            TypeNameHandling = TypeNameHandling.None, MaxDepth = 16,
            Converters = { new IdentityConverter(), new Newtonsoft.Json.Converters.StringEnumConverter() }
        });
        internal static JToken Encode(object value) => value == null ? JValue.CreateNull() : JToken.FromObject(value, Serializer());
        internal static T Decode<T>(JToken value) => value.ToObject<T>(Serializer());
        internal static SmartObject Smart(string kind, JToken value)
        {
            switch (kind) {
                case "Point": return Decode<SmartPoint3D>(value);
                case "Direction": return Decode<SmartDirection3D>(value);
                case "Axis": return Decode<SmartAxis3D>(value);
                case "Plane": return Decode<SmartPlane3D>(value);
                case "Frame": return Decode<SmartFrame3D>(value);
                case "Shape": return new SmartShape(Decode<ElementId>(value));
                default: throw new ArgumentException("Unsupported native selection type.");
            }
        }
        private sealed class IdentityConverter : JsonConverter
        {
            public override bool CanConvert(Type t) => t == typeof(ElementId) || t == typeof(DocumentId) || t == typeof(ItemLabel) || t == typeof(ElementItemId);
            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                JToken token;
                if (value is DocumentId doc) token = doc.IsEmpty ? JValue.CreateNull() : new JValue(doc.PdmDocumentId);
                else if (value is ElementId element) token = element.IsEmpty ? JValue.CreateNull() : new JObject { ["documentId"] = element.DocumentId.PdmDocumentId, ["id"] = element.Id };
                else if (value is ElementItemId item) token = item.IsEmpty ? JValue.CreateNull() : new JObject { ["element"] = Encode(item.ElementId), ["label"] = Encode(item.ItemLabel) };
                else { var label = (ItemLabel)value; token = label.IsEmpty ? JValue.CreateNull() : new JObject { ["type"] = label.Type, ["id"] = label.Id, ["moniker"] = label.Moniker, ["name"] = label.Name }; }
                token.WriteTo(writer);
            }
            public override object ReadJson(JsonReader reader, Type type, object existingValue, JsonSerializer serializer)
            {
                var token = JToken.Load(reader);
                if (type == typeof(DocumentId)) return token.Type == JTokenType.Null ? DocumentId.Empty : new DocumentId((string)token);
                if (type == typeof(ElementId)) return token.Type == JTokenType.Null ? ElementId.Empty : new ElementId(new DocumentId((string)token["documentId"]), (int)token["id"]);
                if (type == typeof(ElementItemId)) return token.Type == JTokenType.Null ? ElementItemId.Empty : new ElementItemId(Decode<ElementId>(token["element"]), Decode<ItemLabel>(token["label"]));
                return token.Type == JTokenType.Null ? ItemLabel.Empty : new ItemLabel((byte)(int)token["type"], (int)token["id"], (string)token["moniker"] ?? "", (string)token["name"]);
            }
        }
    }
}

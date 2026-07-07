using System;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace RagTask.Models
{
    public class ChatMessageModel
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string? Id { get; set; }

        public string Sender { get; set; } = ""; 

        public string Content { get; set; } = "";

        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }
}

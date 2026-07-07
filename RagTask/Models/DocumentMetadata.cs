using System;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace RagTask.Models
{
    public class DocumentMetadata
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string? Id { get; set; }

        public string FileName { get; set; } = "";

        public DateTime UploadTime { get; set; } = DateTime.UtcNow;

        public int ChunkCount { get; set; }
    }
}

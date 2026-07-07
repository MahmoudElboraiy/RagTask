using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using OpenAI;
using OpenAI.Embeddings;
using OpenAI.Chat;
using MongoDB.Driver;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;
using RagTask.Models;

namespace RagTask.Services
{
    public class DocumentService : IDocumentService
    {
        private readonly string _openAiApiKey;
        private readonly IMongoCollection<DocumentChunk> _chunksCollection;
        private readonly IMongoCollection<ChatMessageModel> _chatCollection;
        private readonly IMongoCollection<DocumentMetadata> _metadataCollection;

        public DocumentService(IConfiguration configuration)
        {
            _openAiApiKey = configuration["OpenAi:ApiKey"] ?? throw new ArgumentNullException("OpenAi:ApiKey configuration is missing.");
            
            var connectionString = configuration["MongoDB:ConnectionString"] ?? throw new ArgumentNullException("MongoDB:ConnectionString configuration is missing.");
            var databaseName = configuration["MongoDB:DatabaseName"] ?? "FileChatDb";

            var client = new MongoClient(connectionString);
            var database = client.GetDatabase(databaseName);

            _chunksCollection = database.GetCollection<DocumentChunk>("DocumentChunks");
            _chatCollection = database.GetCollection<ChatMessageModel>("ChatMessages");
            _metadataCollection = database.GetCollection<DocumentMetadata>("DocumentMetadata");
        }

        public async Task ProcessAndStoreDocumentAsync(string fileName, string documentText)
        {
            await _chunksCollection.DeleteManyAsync(Builders<DocumentChunk>.Filter.Empty);
            await _metadataCollection.DeleteManyAsync(Builders<DocumentMetadata>.Filter.Empty);
            await _chatCollection.DeleteManyAsync(Builders<ChatMessageModel>.Filter.Empty);

            var chunks = ChunkText(documentText, chunkSize: 500, overlap: 50);
            if (chunks.Count == 0) return;

            var client = new OpenAIClient(_openAiApiKey);
            var embeddingClient = client.GetEmbeddingClient("text-embedding-3-small");

            var documentChunks = new List<DocumentChunk>();
            foreach (var chunk in chunks)
            {
                var response = await embeddingClient.GenerateEmbeddingAsync(chunk);
                var embeddingFloats = response.Value.ToFloats().ToArray().ToList();

                documentChunks.Add(new DocumentChunk
                {
                    Text = chunk,
                    Embedding = embeddingFloats,
                    CreatedAt = DateTime.UtcNow
                });
            }

            await _chunksCollection.InsertManyAsync(documentChunks);

            var metadata = new DocumentMetadata
            {
                FileName = fileName,
                UploadTime = DateTime.UtcNow,
                ChunkCount = chunks.Count
            };
            await _metadataCollection.InsertOneAsync(metadata);
        }

        public async Task<string> AnswerQuestionAsync(string userQuery)
        {
            var client = new OpenAIClient(_openAiApiKey);

            var embeddingClient = client.GetEmbeddingClient("text-embedding-3-small");
            var queryVector = (await embeddingClient.GenerateEmbeddingAsync(userQuery)).Value.ToFloats().ToArray().ToList();

            var allChunks = await _chunksCollection.Find(Builders<DocumentChunk>.Filter.Empty).ToListAsync();
            if (allChunks.Count == 0)
            {
                string noDocMsg = "Please upload a document first before asking questions.";
                await AddChatMessageAsync("User", userQuery);
                await AddChatMessageAsync("AI", noDocMsg);
                return noDocMsg;
            }

            var topChunks = allChunks
                .Select(chunk => new { Chunk = chunk, Similarity = CosineSimilarity(queryVector, chunk.Embedding) })
                .OrderByDescending(x => x.Similarity)
                .Take(3)
                .Select(x => x.Chunk)
                .ToList();

            string context = string.Join("\n\n", topChunks.Select(r => r.Text));

            var chatClient = client.GetChatClient("gpt-4o-mini");

            string systemPrompt = $@"
                You are a helpful assistant. Use ONLY the following context to answer the user's question. 
                If the answer cannot be found in the context, reply with 'I cannot find the answer based on the uploaded document.'

                Context: {context}";

            var messages = new List<ChatMessage>
            {
                new SystemChatMessage(systemPrompt)
            };

            var history = await GetChatHistoryAsync();
            foreach (var msg in history.TakeLast(6))
            {
                if (msg.Sender.Equals("User", StringComparison.OrdinalIgnoreCase))
                {
                    messages.Add(new UserChatMessage(msg.Content));
                }
                else
                {
                    messages.Add(new AssistantChatMessage(msg.Content));
                }
            }

            messages.Add(new UserChatMessage(userQuery));

            var completion = await chatClient.CompleteChatAsync(messages);
            string answer = completion.Value.Content[0].Text;

            await AddChatMessageAsync("User", userQuery);
            await AddChatMessageAsync("AI", answer);

            return answer;
        }

        public async Task<List<ChatMessageModel>> GetChatHistoryAsync()
        {
            return await _chatCollection.Find(Builders<ChatMessageModel>.Filter.Empty)
                                        .SortBy(m => m.Timestamp)
                                        .ToListAsync();
        }

        public async Task AddChatMessageAsync(string sender, string content)
        {
            var message = new ChatMessageModel
            {
                Sender = sender,
                Content = content,
                Timestamp = DateTime.UtcNow
            };
            await _chatCollection.InsertOneAsync(message);
        }

        public async Task ClearChatHistoryAsync()
        {
            await _chatCollection.DeleteManyAsync(Builders<ChatMessageModel>.Filter.Empty);
        }

        public async Task<DocumentMetadata?> GetActiveDocumentMetadataAsync()
        {
            return await _metadataCollection.Find(Builders<DocumentMetadata>.Filter.Empty)
                                            .FirstOrDefaultAsync();
        }

        private float CosineSimilarity(List<float> vectorA, List<float> vectorB)
        {
            if (vectorA.Count != vectorB.Count)
                return 0f;

            float dotProduct = 0f;
            float normA = 0f;
            float normB = 0f;

            for (int i = 0; i < vectorA.Count; i++)
            {
                dotProduct += vectorA[i] * vectorB[i];
                normA += vectorA[i] * vectorA[i];
                normB += vectorB[i] * vectorB[i];
            }

            if (normA == 0f || normB == 0f)
                return 0f;

            return dotProduct / ((float)Math.Sqrt(normA) * (float)Math.Sqrt(normB));
        }

        private List<string> ChunkText(string text, int chunkSize, int overlap)
        {
            var chunks = new List<string>();
            if (string.IsNullOrEmpty(text)) return chunks;

            int currentIndex = 0;
            while (currentIndex < text.Length)
            {
                int length = Math.Min(chunkSize, text.Length - currentIndex);
                chunks.Add(text.Substring(currentIndex, length));

                currentIndex += (chunkSize - overlap);
                if (currentIndex >= text.Length || chunkSize >= text.Length) break;
            }
            return chunks;
        }

        public string ExtractTextFromDocx(Stream fileStream)
        {
            using var wordDoc = WordprocessingDocument.Open(fileStream, false);
            var body = wordDoc.MainDocumentPart?.Document?.Body;
            return body == null ? "" : body.InnerText;
        }

        public string ExtractTextFromPdf(Stream fileStream)
        {
            var sb = new System.Text.StringBuilder();
            using var pdf = PdfDocument.Open(fileStream);
            foreach (var page in pdf.GetPages())
            {
                sb.AppendLine(page.Text);
            }
            return sb.ToString();
        }
    }
}

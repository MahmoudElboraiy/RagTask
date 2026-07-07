using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using RagTask.Models;

namespace RagTask.Services
{
    public interface IDocumentService
    {
        Task ProcessAndStoreDocumentAsync(string fileName, string documentText);
        Task<string> AnswerQuestionAsync(string userQuery);
        string ExtractTextFromDocx(Stream fileStream);
        string ExtractTextFromPdf(Stream fileStream);
        Task<List<ChatMessageModel>> GetChatHistoryAsync();
        Task AddChatMessageAsync(string sender, string content);
        Task ClearChatHistoryAsync();
        Task<DocumentMetadata?> GetActiveDocumentMetadataAsync();
    }
}

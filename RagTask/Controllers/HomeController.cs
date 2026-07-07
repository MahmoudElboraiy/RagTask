using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RagTask.Services;

namespace RagTask.Controllers
{
    public class HomeController : Controller
    {
        private readonly IDocumentService _documentService;

        public HomeController(IDocumentService documentService)
        {
            _documentService = documentService;
        }

        public IActionResult Index()
        {
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> UploadDocument(IFormFile uploadedFile)
        {
            if (uploadedFile == null || uploadedFile.Length == 0)
            {
                ModelState.AddModelError("", "Please select a valid file.");
                return View("Index");
            }

            string documentText = "";
            var extension = Path.GetExtension(uploadedFile.FileName).ToLower();

            try
            {
                if (extension == ".txt")
                {
                    using var reader = new StreamReader(uploadedFile.OpenReadStream());
                    documentText = await reader.ReadToEndAsync();
                }
                else if (extension == ".docx")
                {
                    documentText = _documentService.ExtractTextFromDocx(uploadedFile.OpenReadStream());
                }
                else if (extension == ".pdf")
                {
                    documentText = _documentService.ExtractTextFromPdf(uploadedFile.OpenReadStream());
                }
                else
                {
                    ModelState.AddModelError("", "Only .txt, .docx and .pdf files are supported.");
                    return View("Index");
                }

                await _documentService.ProcessAndStoreDocumentAsync(uploadedFile.FileName, documentText);
                return RedirectToAction("Chat");
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", $"Error processing document: {ex.Message}");
                return View("Index");
            }
        }

        public async Task<IActionResult> Chat()
        {
            var history = await _documentService.GetChatHistoryAsync();
            var metadata = await _documentService.GetActiveDocumentMetadataAsync();

            ViewBag.ChatHistory = history;
            ViewBag.Metadata = metadata;

            return View();
        }

        [HttpPost]
        public async Task<IActionResult> AskQuestion(string userQuery)
        {
            if (string.IsNullOrWhiteSpace(userQuery))
            {
                return RedirectToAction("Chat");
            }

            try
            {
                await _documentService.AnswerQuestionAsync(userQuery);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = $"Error generating response: {ex.Message}";
            }

            return RedirectToAction("Chat");
        }

        [HttpPost]
        public async Task<IActionResult> ClearChat()
        {
            await _documentService.ClearChatHistoryAsync();
            return RedirectToAction("Chat");
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace LMStudioBatchTranslate
{
    class Program
    {
        // Reuse HttpClient
        private static readonly HttpClient _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        // LM Studio / OpenAI-compatible endpoint + model
        private const string Endpoint = "http://192.168.46.1:1234/v1/chat/completions";
        private const string Model    = "towerinstruct-7b-v0.2-en2es";

        // Regex to match a single-line <resource key="...">inner</resource>
        // NOTE: We process line-by-line per requirements; inner text must be on the same line.
        private static readonly Regex ResourceRegex =
            new Regex(@"<resource\s+key=""([^""]+)"">([\s\S]*?)</resource>",
                      RegexOptions.Compiled);

        static void Main(string[] args)
        {
            Console.Write("Input file path: ");
            var inputPath = Console.ReadLine();

            Console.Write("Output file path: ");
            var outputPath = Console.ReadLine();

            Console.Write("Target language (e.g., German, Spanish): ");
            var targetLanguage = Console.ReadLine();

            if (string.IsNullOrWhiteSpace(inputPath) ||
                string.IsNullOrWhiteSpace(outputPath) ||
                string.IsNullOrWhiteSpace(targetLanguage))
            {
                Console.WriteLine("Error: input path, output path, and target language are required.");
                return;
            }

            try
            {
                ProcessFile(inputPath, outputPath, targetLanguage);
                Console.WriteLine("Done. Output written to: " + outputPath);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Failed: " + ex.Message);
            }
        }

        private static void ProcessFile(string inputPath, string outputPath, string targetLanguage)
        {
            if (!File.Exists(inputPath))
                throw new FileNotFoundException("Input file not found.", inputPath);

            var cache = new Dictionary<string, string>(StringComparer.Ordinal);
            var systemMessage =
                "You are a professional medical translator specializing in healthcare software UI. " +
                "Return only the translated text, no quotes, no explanations.";

            using (var reader = new StreamReader(inputPath, Encoding.UTF8, true))
            using (var writer = new StreamWriter(outputPath, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var m = ResourceRegex.Match(line);
                    if (!m.Success)
                    {
                        writer.WriteLine(line);
                        continue;
                    }

                    // Capture groups
                    var key = m.Groups[1].Value;
                    var inner = m.Groups[2].Value;

                    string translated = inner;

                    // Only translate non-empty content
                    if (!string.IsNullOrWhiteSpace(inner))
                    {
                        // Use cache to reduce API calls
                        if (!cache.TryGetValue(inner, out translated))
                        {
                            translated = TranslateUILabel(inner, targetLanguage, systemMessage);
                            // Fallback to original if translation failed hard
                            if (string.IsNullOrWhiteSpace(translated))
                                translated = inner;

                            cache[inner] = translated;
                        }
                    }

                    // Escape XML-reserved characters for text node safety
                    var escaped = EscapeForXmlText(translated);

                    // Reconstruct the same structure: keep key as-is, replace inner text only
                    var rebuilt = string.Format("<resource key=\"{0}\">{1}</resource>", key, escaped);

                    // Replace only the matched segment on the line (preserves surrounding whitespace/comments, etc.)
                    var outputLine = line.Substring(0, m.Index) + rebuilt + line.Substring(m.Index + m.Length);

                    writer.WriteLine(outputLine);
                }
            }
        }

        private static string TranslateUILabel(string uiText, string targetLanguage, string systemMessage)
        {
            // Compose user prompt
            var userPrompt = string.Format(
                "Translate the following English UI string into {0}. " +
                "Return only the translation:\n\n{1}",
                targetLanguage, uiText);

            var request = new ChatCompletionRequest
            {
                Model = Model,
                Messages = new System.Collections.Generic.List<ChatMessage>
                {
                    new ChatMessage { Role = "system", Content = systemMessage },
                    new ChatMessage { Role = "user",   Content = userPrompt }
                },
                Temperature = 0.2
            };

            try
            {
                var body = Serialize(request);
                using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                {
                    var response = _http.PostAsync(Endpoint, content).Result;
                    var payload  = response.Content.ReadAsStringAsync().Result;

                    if (!response.IsSuccessStatusCode)
                        return null;

                    var parsed = Deserialize<ChatCompletionResponse>(payload);
                    if (parsed != null && parsed.Choices != null && parsed.Choices.Count > 0)
                    {
                        // Standard schema: choices[0].message.content
                        var msg = parsed.Choices[0].Message;
                        if (msg != null && !string.IsNullOrEmpty(msg.Content))
                            return msg.Content.Trim();

                        // Fallback for some backends: choices[0].text
                        var txt = parsed.Choices[0].Text;
                        if (!string.IsNullOrEmpty(txt))
                            return txt.Trim();
                    }
                }
            }
            catch
            {
                // Intentionally swallow to allow fallback behavior (original text)
            }

            return null;
        }

        private static string EscapeForXmlText(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            // Escape minimal set for element text
            return s
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;");
        }

        // --- JSON (DataContract) helpers ---

        private static string Serialize<T>(T obj)
        {
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, obj);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static T Deserialize<T>(string json) where T : class
        {
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return ser.ReadObject(ms) as T;
            }
        }
    }

    // --- DTOs for OpenAI-compatible / LM Studio responses ---

    [DataContract]
    class ChatCompletionRequest
    {
        [DataMember(Name = "model")]
        public string Model { get; set; }

        [DataMember(Name = "messages")]
        public List<ChatMessage> Messages { get; set; }

        [DataMember(Name = "temperature", EmitDefaultValue = false)]
        public double? Temperature { get; set; }
    }

    [DataContract]
    class ChatMessage
    {
        [DataMember(Name = "role")]
        public string Role { get; set; }

        [DataMember(Name = "content")]
        public string Content { get; set; }
    }

    [DataContract]
    class ChatCompletionResponse
    {
        [DataMember(Name = "choices")]
        public List<Choice> Choices { get; set; }
    }

    [DataContract]
    class Choice
    {
        // Standard chat schema
        [DataMember(Name = "message", EmitDefaultValue = false)]
        public ChatMessage Message { get; set; }

        // Some LM Studio variants
        [DataMember(Name = "text", EmitDefaultValue = false)]
        public string Text { get; set; }
    }
}

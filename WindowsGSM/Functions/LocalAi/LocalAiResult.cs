using System;

namespace WindowsGSM.Functions.LocalAi
{
    public sealed class LocalAiResult
    {
        public bool Ok;
        public string Text;

        public static LocalAiResult Success(string text)
        {
            return new LocalAiResult { Ok = true, Text = text ?? string.Empty };
        }

        public static LocalAiResult Fail(string error)
        {
            return new LocalAiResult { Ok = false, Text = error ?? "WindowsGSM refused the call." };
        }

        public string ReplyText()
        {
            return Text ?? string.Empty;
        }
    }
}

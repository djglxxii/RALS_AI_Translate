using System.Runtime.Serialization;

namespace LMStudioTest
{
    [DataContract]
    public class LmContent
    {
        [DataMember]
        public string role { get; set; }
        [DataMember]
        public string content { get; set; }
    }
}
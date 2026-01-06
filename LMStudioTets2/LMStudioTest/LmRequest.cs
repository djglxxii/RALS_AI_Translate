using System.Runtime.Serialization;

namespace LMStudioTest
{
    [DataContract]
    class LmRequest
    {
        [DataMember]
        public string model { get; set; } = "google/gemma-3-12b";
        
        [DataMember]
        public LmContent[] messages { get; set; }

        [DataMember] 
        public double temperature { get; set; } = 0.2; 
        
        [DataMember]
        public int max_tokens { get; set; } = 512;
    }
}
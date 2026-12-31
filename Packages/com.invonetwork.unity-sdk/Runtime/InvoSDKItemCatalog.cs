using System.Collections.Generic;
using UnityEngine;

namespace InvoSDK
{
    [CreateAssetMenu(fileName = "InvoSDKItemCatalog", menuName = "InvoSDK/Item Catalog", order = 2)]
    public class InvoSDKItemCatalog : ScriptableObject
    {
        /// <summary>Resources name of the project's own catalog (Assets/InvoSDK/Resources).</summary>
        public const string ResourceName = "InvoSDKItemCatalog";

        /// <summary>Resources name of the Demo's sample catalog, used until the project has its own.</summary>
        public const string DemoResourceName = "InvoDemoItemCatalog";

        public List<InvoSDKItem> items = new List<InvoSDKItem>();

        /// <summary>The project's catalog, or the Demo's sample catalog when there is none. Null when neither exists.</summary>
        public static InvoSDKItemCatalog Load()
        {
            var catalog = Resources.Load<InvoSDKItemCatalog>(ResourceName);
            return catalog != null ? catalog : Resources.Load<InvoSDKItemCatalog>(DemoResourceName);
        }
    }
}

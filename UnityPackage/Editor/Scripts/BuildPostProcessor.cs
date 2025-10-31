using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace PsiIntegration.Editor
{
    public class BuildPostProcessor
    {
        [PostProcessBuildAttribute(1)]
        public static void OnPostprocessBuild(BuildTarget target, string pathToBuiltProject)
        {
            if (target == BuildTarget.WSAPlayer)
            {
                string appxManifestPath = Path.Combine(pathToBuiltProject, Application.productName, "Package.appxmanifest");

                XDocument xdoc = XDocument.Load(appxManifestPath);

                XNamespace defaultNamespace = xdoc.Root.GetDefaultNamespace();
                XNamespace uapNamespace = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
                XNamespace rescapNamespace = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";

                AddNamespaceIfNotExists("uap", uapNamespace);
                AddNamespaceIfNotExists("rescap", rescapNamespace);

                XElement rootCapabilitiesElement = xdoc.Descendants(defaultNamespace + "Capabilities").FirstOrDefault();
                AddCapabilityIfNotExists(uapNamespace, "Capability", "documentsLibrary", true);
                AddCapabilityIfNotExists(rescapNamespace, "Capability", "perceptionSensorsExperimental", true);
                AddCapabilityIfNotExists(defaultNamespace, "DeviceCapability", "backgroundSpatialPerception");
                xdoc.Save(appxManifestPath);

                void AddNamespaceIfNotExists(string prefix, XNamespace xmlns, bool addToIgnorableNamespaces = true)
                {
                    if (xdoc.Root.Attribute(XNamespace.Xmlns + prefix) == null)
                        xdoc.Root.Add(new XAttribute(XNamespace.Xmlns + prefix, xmlns.NamespaceName));

                    if (addToIgnorableNamespaces)
                    {
                        XAttribute ignAttr = xdoc.Root.Attribute("IgnorableNamespaces");
                        if (ignAttr == null)
                        {
                            // no IgnorableNamespaces yet, so create it
                            xdoc.Root.Add(new XAttribute("IgnorableNamespaces", prefix));
                        }
                        else
                        {
                            // split on whitespace, avoid duplicates
                            List<string> parts = ignAttr.Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                            if (!parts.Contains(prefix))
                            {
                                parts.Add(prefix);
                                ignAttr.Value = string.Join(" ", parts);
                            }
                        }
                    }
                }

                void AddCapabilityIfNotExists(XNamespace xmlns, string elementLocalName, string capabilityType, bool defaultAddToBeginning = false)
                {
                    if (rootCapabilitiesElement != null && rootCapabilitiesElement.Elements(xmlns + elementLocalName)
                        .All(capability => capability.Attribute("Name")?.Value != capabilityType))
                    {
                        XElement newCapabilityElement = new(xmlns + elementLocalName, new XAttribute("Name", capabilityType));
                        
                        XElement lastElementInCategory = rootCapabilitiesElement.Elements()
                            .LastOrDefault(e => e.Name.LocalName == elementLocalName);
                        
                        if (lastElementInCategory != null)
                        {
                            lastElementInCategory.AddAfterSelf(newCapabilityElement);
                        }
                        else
                        {
                            if (defaultAddToBeginning)
                                rootCapabilitiesElement.AddFirst(newCapabilityElement);
                            else
                                rootCapabilitiesElement.Add(newCapabilityElement);
                        }
                    }
                }
            }
        }
    }
}

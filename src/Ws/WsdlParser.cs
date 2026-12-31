using System;
using System.Collections.Generic;
using System.Net;
using System.Web.Services.Description;
using System.Xml;
using System.Xml.Schema;

namespace CommTool
{
    /// <summary>WSDL 方法的一个参数。</summary>
    public class WsParam
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public WsParam() { Name = ""; Type = "string"; }
    }

    /// <summary>WSDL 里的一个 SOAP 方法。</summary>
    public class WsMethod
    {
        public string Name { get; set; }
        public string Doc { get; set; }
        /// <summary>SOAPAction（1.1 头用）</summary>
        public string Action { get; set; }
        /// <summary>true = 本方法只在 SOAP 1.2 绑定里</summary>
        public bool Only12 { get; set; }
        public List<WsParam> Params { get; set; }
        public string Sig()
        {
            var sb = new System.Text.StringBuilder(Name).Append('(');
            for (int i = 0; i < Params.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(Params[i].Name);
            }
            return sb.Append(')').ToString();
        }
        public WsMethod() { Name = ""; Doc = ""; Action = ""; Params = new List<WsParam>(); }
    }

    /// <summary>解析出来的一个服务。</summary>
    public class WsService
    {
        public string Name { get; set; }
        /// <summary>目标命名空间</summary>
        public string Ns { get; set; }
        /// <summary>SOAP 1.1 端点（soap:address）</summary>
        public string Addr11 { get; set; }
        /// <summary>SOAP 1.2 端点（soap12:address）</summary>
        public string Addr12 { get; set; }
        public List<WsMethod> Methods { get; set; }
        public WsService() { Name = ""; Ns = ""; Addr11 = ""; Addr12 = ""; Methods = new List<WsMethod>(); }
    }

    /// <summary>
    /// 用 System.Web.Services.Description 解析 WSDL（.NET 自带，不加依赖）。
    /// 主要面向 .asmx / doc-literal-wrapped 这种 LIS 常见写法：
    /// input part 带 element → 去 schema 里把 wrapping element 的子元素拆成参数表。
    /// rpc 样式就用 part 名 + part 类型直接当参数。
    /// </summary>
    public static class WsdlParser
    {
        /// <summary>从地址拉取并解析 WSDL。地址结尾不带 ?wsdl 时自动补上（已有 query 不补）。</summary>
        public static WsService Load(string url)
        {
            string u = url.Trim();
            if (u.EndsWith("?wsdl", StringComparison.OrdinalIgnoreCase) == false &&
                u.IndexOf('?') < 0 &&
                u.IndexOf("wsdl", StringComparison.OrdinalIgnoreCase) < 0)
            {
                u = u.TrimEnd('/') + "?wsdl";
            }
            // ServiceDescription.Read(字符串) 会当本地文件路径处理（报"不支持 URI 格式"），自己拉回来再解析
            ServiceDescription desc;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(u);
                req.Method = "GET";
                req.Timeout = 20000;
                req.ReadWriteTimeout = 20000;
                using (var resp = req.GetResponse())
                using (var rs = resp.GetResponseStream())
                {
                    desc = ServiceDescription.Read(rs);
                }
            }
            catch (Exception ex)
            {
                throw new ApplicationException("拉取 WSDL 失败：" + ex.Message);
            }
            return Parse(desc);
        }

        public static WsService Parse(ServiceDescription desc)
        {
            var svc = new WsService { Ns = desc.TargetNamespace ?? "" };

            // 收集 1.1 / 1.2 的绑定和地址
            foreach (Service s in desc.Services)
            {
                foreach (Port port in s.Ports)
                {
                    foreach (var ext in port.Extensions)
                    {
                        var a11 = ext as SoapAddressBinding;
                        var a12 = ext as Soap12AddressBinding;
                        if (a11 != null && svc.Addr11.Length == 0) svc.Addr11 = a11.Location;
                        if (a12 != null && svc.Addr12.Length == 0) svc.Addr12 = a12.Location;
                    }
                    if (svc.Name.Length == 0)
                    {
                        svc.Name = s.Name;
                        AnalyzePort(desc, port, svc);
                    }
                    else
                    {
                        AnalyzePort(desc, port, svc);   // 其它端口的方法也收进来（去重）
                    }
                }
            }
            if (svc.Methods.Count == 0)
            {
                // 没有 SOAP 绑定的极端情况：把所有绑定都扫一遍
                foreach (Binding b in desc.Bindings) AnalyzeBinding(desc, b, svc);
            }
            return svc;
        }

        /// <summary>按端口找绑定再分析方法。port.Binding 是 XmlQualifiedName，绑定集合按名索引。</summary>
        static void AnalyzePort(ServiceDescription desc, Port port, WsService svc)
        {
            Binding binding = null;
            try { binding = desc.Bindings[port.Binding.Name]; } catch { }
            if (binding != null) AnalyzeBinding(desc, binding, svc);
        }

        static void AnalyzeBinding(ServiceDescription desc, Binding binding, WsService svc)
        {
            if (binding == null) return;

            bool soap12 = false;
            foreach (var ext in binding.Extensions)
                if (ext is Soap12Binding) { soap12 = true; break; }
            if (soap12 && svc.Addr12.Length == 0) return;   // 1.2 绑定但没有 1.2 端点，跳过（避免方法重复）

            PortType pt;
            try { pt = desc.PortTypes[binding.Type.Name]; } catch { return; }
            if (pt == null) return;

            foreach (OperationBinding ob in binding.Operations)
            {
                string action = "";
                bool op12 = soap12;
                foreach (var ext in ob.Extensions)
                {
                    var so = ext as SoapOperationBinding;
                    if (so != null && !op12) action = so.SoapAction ?? "";
                    var so12 = ext as Soap12OperationBinding;
                    if (so12 != null) { op12 = true; if (action.Length == 0) action = so12.SoapAction ?? ""; }
                }

                Operation op = FindOp(pt, ob.Name);
                if (op == null) continue;
                if (svc.Methods.Exists(x => x.Name == op.Name)) continue;

                var wm = new WsMethod { Name = op.Name, Doc = op.Documentation ?? "", Action = action, Only12 = op12 };
                Message input = null;
                try
                {
                    var im = op.Messages.Input;
                    if (im != null) input = desc.Messages[im.Message.Name];
                }
                catch { }
                if (input != null) CollectParams(desc, input, wm);
                svc.Methods.Add(wm);
            }
        }

        static Operation FindOp(PortType pt, string name)
        {
            foreach (Operation op in pt.Operations)
                if (op.Name == name) return op;
            return null;
        }

        /// <summary>从 input message 拆参数：doc/lit 取 wrapping element 的子元素；rpc 取 part 本身。</summary>
        static void CollectParams(ServiceDescription desc, Message msg, WsMethod m)
        {
            foreach (MessagePart part in msg.Parts)
            {
                if (part.Element != null && !part.Element.IsEmpty)
                {
                    // doc/literal：part 指向一个 wrapping element
                    foreach (XmlSchema sch in desc.Types.Schemas)
                    {
                        var el = FindElement(sch, part.Element.Name);
                        if (el == null) continue;
                        var kids = ElementChildren(sch, el);
                        if (kids != null && kids.Count > 0)
                        {
                            foreach (var k in kids) m.Params.Add(k);
                            return;
                        }
                    }
                    // schema 里没拆出来，至少把 wrapping element 自己当一个参数
                    m.Params.Add(new WsParam { Name = part.Element.Name, Type = part.Element.Name });
                    return;
                }
                if (part.Type != null && !part.Type.IsEmpty)
                {
                    // rpc：part 名就是参数名，类型取本地名
                    string t = part.Type.Name ?? "string";
                    if (t.IndexOf(':') >= 0) t = t.Substring(t.IndexOf(':') + 1);
                    m.Params.Add(new WsParam { Name = part.Name, Type = t });
                }
            }
        }

        static XmlSchemaElement FindElement(XmlSchema sch, string name)
        {
            foreach (var o in sch.Items)
            {
                var el = o as XmlSchemaElement;
                if (el != null && el.Name == name) return el;
            }
            return null;
        }

        /// <summary>取 wrapping element（sequence）里子元素的参数表；空 complexType 返回空表。</summary>
        static List<WsParam> ElementChildren(XmlSchema sch, XmlSchemaElement el)
        {
            var ct = el.SchemaType as XmlSchemaComplexType;
            if (ct == null) return null;
            if (ct.Particle == null && ct.Attributes.Count == 0) return new List<WsParam>();   // <complexType/> 没内容
            var seq = ct.Particle as XmlSchemaSequence;
            if (seq == null)
            {
                // 也可能是 all / choice
                var all = ct.Particle as XmlSchemaAll;
                if (all != null)
                {
                    var l2 = new List<WsParam>();
                    foreach (XmlSchemaObject o in all.Items) AddParam(l2, sch, o as XmlSchemaElement);
                    return l2;
                }
                return null;
            }
            var list = new List<WsParam>();
            foreach (XmlSchemaObject o in seq.Items) AddParam(list, sch, o as XmlSchemaElement);
            return list;
        }

        static void AddParam(List<WsParam> list, XmlSchema sch, XmlSchemaElement el)
        {
            if (el == null || el.Name == null) return;
            string type = "string";
            if (el.SchemaTypeName != null && !el.SchemaTypeName.IsEmpty)
            {
                // 先看是不是本 schema 里的自定义类型，取本地名即可（LIS 接口基本是 xsd 内置类型）
                var tn = el.SchemaTypeName.Name;
                if (tn.IndexOf(':') >= 0) tn = tn.Substring(tn.IndexOf(':') + 1);
                type = XsdName(tn);
            }
            else if (el.SchemaType is XmlSchemaSimpleType)
            {
                var st = (XmlSchemaSimpleType)el.SchemaType;
                if (st.Content is XmlSchemaSimpleTypeRestriction &&
                    ((XmlSchemaSimpleTypeRestriction)st.Content).BaseTypeName != null)
                    type = XsdName(((XmlSchemaSimpleTypeRestriction)st.Content).BaseTypeName.Name);
            }
            else if (el.SchemaType is XmlSchemaComplexType)
            {
                type = "complexType";
            }
            list.Add(new WsParam { Name = el.Name, Type = type });
        }

        static string XsdName(string t)
        {
            switch (t)
            {
                case "int": case "integer": case "long": case "short": case "byte":
                case "unsignedInt": case "unsignedLong": case "nonNegativeInteger": case "positiveInteger":
                    return "int";
                case "double": case "decimal": case "float":
                    return "double";
                case "boolean":
                    return "boolean";
                case "dateTime": return "dateTime";
                case "base64Binary": return "base64";
                default: return "string";
            }
        }
    }
}

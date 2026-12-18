using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace UwfTeacher
{
    /// <summary>16px 网格线性图标：全部为 stroke Geometry（Wui.Icon 引用，描边宽 1.6）。</summary>
    public static class Icons
    {
        private static readonly Dictionary<string, string> DataMap = Build();

        private static Dictionary<string, string> Build()
        {
            Dictionary<string, string> m = new Dictionary<string, string>();
            m["monitor"] = "M2,3.5 H14 V11.5 H2 Z M6,14 H10 M8,11.5 V14";
            m["fleet"] = "M2,4 H5 M2,8 H5 M2,12 H5 M7.5,4 H14 M7.5,8 H14 M7.5,12 H14";
            m["shield"] = "M8,1.8 L13.5,3.8 V8 C13.5,11.4 11,13.5 8,14.4 C5,13.5 2.5,11.4 2.5,8 V3.8 Z M5.5,8 L7.3,9.8 L10.6,6.2";
            m["home"] = "M2.5,8 L8,2.8 L13.5,8 M4,7 V13.5 H12 V7";
            m["wrench"] = "M12.8,4.6 A3.6,3.6 0 1 0 9,8.4 L3.5,13.9 M3.5,13.9 L2.2,12.6 M6.5,9.5 L8.2,11.2";
            m["gear"] = "M8,5.2 A2.8,2.8 0 1 0 8,10.8 A2.8,2.8 0 1 0 8,5.2 M8,1.5 V3.3 M8,12.7 V14.5 M1.5,8 H3.3 M12.7,8 H14.5 M3.4,3.4 L4.7,4.7 M11.3,11.3 L12.6,12.6 M12.6,3.4 L11.3,4.7 M4.7,11.3 L3.4,12.6";
            m["database"] = "M3,3.5 C3,2.4 5.2,1.8 8,1.8 C10.8,1.8 13,2.4 13,3.5 C13,4.6 10.8,5.2 8,5.2 C5.2,5.2 3,4.6 3,3.5 M3,3.5 V12.5 C3,13.6 5.2,14.2 8,14.2 C10.8,14.2 13,13.6 13,12.5 V3.5 M3,8 C3,9.1 5.2,9.7 8,9.7 C10.8,9.7 13,9.1 13,8";
            m["log"] = "M3.5,2 H10.5 L13,4.5 V14 H3.5 Z M10.5,2 V4.5 H13 M5.5,7.2 H11 M5.5,9.7 H11 M5.5,12.2 H9";
            m["refresh"] = "M13.2,6.8 A5.6,5.6 0 1 0 13.6,9 M13.6,2.5 V6.5 H9.8";
            m["restart"] = "M13.5,8 A5.5,5.5 0 1 1 8,2.5 M8,2.5 H11.3 M8,2.5 V5.3";
            m["search"] = "M7,2.5 A4.5,4.5 0 1 0 7,11.5 A4.5,4.5 0 1 0 7,2.5 M10.5,10.5 L14,14";
            m["plus"] = "M8,3 V13 M3,8 H13";
            m["sun"] = "M8,4.8 A3.2,3.2 0 1 0 8,11.2 A3.2,3.2 0 1 0 8,4.8 M8,1 V2.3 M8,13.7 V15 M1,8 H2.3 M13.7,8 H15 M3.1,3.1 L4,4 M12,12 L12.9,12.9 M12.9,3.1 L12,4 M4,12 L3.1,12.9";
            m["moon"] = "M14,9.2 A6.3,6.3 0 1 1 6.8,2.2 A4.7,4.7 0 0 0 14,9.2 Z";
            m["warn"] = "M8,2 L14.5,13.5 H1.5 Z M8,6.5 V10 M8,11.8 V12.1";
            m["power"] = "M8,2 V8 M4.3,4.2 A5.5,5.5 0 1 0 11.7,4.2";
            m["trash"] = "M3,4.5 H13 M5.5,4.5 V3 H10.5 V4.5 M4,4.5 L4.8,14 H11.2 L12,4.5 M6.7,7 V11.5 M9.3,7 V11.5";
            m["folder"] = "M2,4.5 C2,3.9 2.4,3.5 3,3.5 H6 L7.5,5.2 H13 C13.6,5.2 14,5.6 14,6.2 V12 C14,12.6 13.6,13 13,13 H3 C2.4,13 2,12.6 2,12 Z";
            m["download"] = "M8,2.5 V10 M5,7.2 L8,10.2 L11,7.2 M3,13.5 H13";
            m["play"] = "M4.5,3 L12.5,8 L4.5,13 Z";
            m["info"] = "M8,2 A6,6 0 1 0 8,14 A6,6 0 1 0 8,2 M8,7 V11 M8,4.7 V5";
            m["x"] = "M4,4 L12,12 M12,4 L4,12";
            m["chevron"] = "M4.5,6 L8,9.5 L11.5,6";
            m["package"] = "M2.5,5 L8,2.2 L13.5,5 V11 L8,13.8 L2.5,11 Z M2.5,5 L8,7.8 L13.5,5 M8,7.8 V13.8";
            m["check"] = "M3.5,8.5 L6.8,11.8 L12.5,5.5";
            m["list"] = "M5,4 H14 M5,8 H14 M5,12 H14 M2,4 H2.02 M2,8 H2.02 M2,12 H2.02";
            m["key"] = "M9.5,2.5 A4,4 0 1 0 6.2,8.7 L2.5,12.4 M4.5,10.4 L6,11.9 M6.8,9.2 L5.3,10.7";
            m["image"] = "M2,3.5 H14 V12.5 H2 Z M2,9.8 L5.5,6.8 L8.3,9.3 L10.8,7.3 L14,10 M5.6,5.4 A1.1,1.1 0 1 0 7.8,5.4 A1.1,1.1 0 1 0 5.6,5.4";
            m["link"] = "M5.5,10.5 L10.5,5.5 M8,3.5 L9.5,2 A2.1,2.1 0 0 1 12.4,4.9 L11,6.5 M8,12.5 L6.5,14 A2.1,2.1 0 0 1 3.6,11.1 L5,9.5";
            m["ip"] = "M8,2 A6,6 0 1 0 8,14 A6,6 0 1 0 8,2 M2,8 H14 M8,2 C5.5,4.4 5.5,11.6 8,14 M8,2 C10.5,4.4 10.5,11.6 8,14";
            m["chip"] = "M5,5 H11 V11 H5 Z M2.5,7 H5 M2.5,9 H5 M11,7 H13.5 M11,9 H13.5 M7,2.5 V5 M9,2.5 V5 M7,11 V13.5 M9,11 V13.5";
            m["terminal"] = "M2,3.5 H14 V12.5 H2 Z M4.5,6 L7,8 L4.5,10 M8.3,10.5 H11.5";
            m["filex"] = "M3.5,2 H10.5 L13,4.5 V14 H3.5 Z M10.5,2 V4.5 H13 M6.3,7.3 L9.3,10.3 M9.3,7.3 L6.3,10.3";
            return m;
        }

        public static Geometry Data(string name)
        {
            string s;
            if (DataMap.TryGetValue(name, out s)) return Geometry.Parse(s);
            return Geometry.Parse(DataMap["info"]);
        }

        public static bool Has(string name) { return DataMap.ContainsKey(name); }
    }
}

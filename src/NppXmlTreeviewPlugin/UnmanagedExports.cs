using System;
using System.Linq;
using System.Runtime.InteropServices;

using NppPlugin.DllExport;
using NppPluginNET;

namespace NppXmlTreeviewPlugin
{
    class UnmanagedExports
    {
        [DllExport(CallingConvention = CallingConvention.Cdecl)]
        static bool isUnicode()
        {
            return true;
        }

        [DllExport(CallingConvention = CallingConvention.Cdecl)]
        static void setInfo(NppData notepadPlusData)
        {
            PluginBase.nppData = notepadPlusData;
            Main.CommandMenuInit();
        }

        [DllExport(CallingConvention = CallingConvention.Cdecl)]
        static IntPtr getFuncsArray(ref int nbF)
        {
            nbF = PluginBase._funcItems.Items.Count;
            return PluginBase._funcItems.NativePointer;
        }

        [DllExport(CallingConvention = CallingConvention.Cdecl)]
        static uint messageProc(uint Message, IntPtr wParam, IntPtr lParam)
        {
            return 1;
        }

        static IntPtr _ptrPluginName = IntPtr.Zero;
        [DllExport(CallingConvention = CallingConvention.Cdecl)]
        static IntPtr getName()
        {
            if (_ptrPluginName == IntPtr.Zero)
                _ptrPluginName = Marshal.StringToHGlobalUni(Main.PluginName);
            return _ptrPluginName;
        }

        [DllExport(CallingConvention = CallingConvention.Cdecl)]
        static void beNotified(IntPtr notifyCode)
        {
            SCNotification nc = (SCNotification)Marshal.PtrToStructure(notifyCode, typeof(SCNotification));            switch (nc.nmhdr.code)
            {
                case (uint)NppMsg.NPPN_TBMODIFICATION:
                    PluginBase._funcItems.RefreshItems();
                    Main.SetToolBarIcon();
                    break;
                case (uint)NppMsg.NPPN_READY:
                    if (Main.LoadOpenAtStartup())
                    {
                        Main.myDockableDialog();
                    }
                    break;
                case (uint)NppMsg.NPPN_SHUTDOWN:
                    Main.PluginCleanUp();
                    Marshal.FreeHGlobal(_ptrPluginName);
                    break;
                case (uint)NppMsg.NPPN_FILESAVED:
                case (uint)NppMsg.NPPN_FILEOPENED:
                // Sent once the document is really in the editor: file opened or tab changed.
                case (uint)NppMsg.NPPN_BUFFERACTIVATED:
                    if (null == Main.frmMyDlg)
                    {
                        return;
                    }
                    Main.frmMyDlg.UpdateUserInterface();
                    break;
                case (uint)SciMsg.SCN_MODIFIED:
                    // Never received in 64 bits while the notification structure was wrong. Kept to 32 bits:
                    // it rebuilds the tree on each edit and moves the focus to the tree on indicator changes.
                    if (IntPtr.Size != 4 || null == Main.frmMyDlg
                        || !new[] { 1048576, 2064, 16400 }.Contains(nc.modificationType))
                    {
                        return;
                    }
                    
                    // Mouse selection.
                    // TODO: and if I use keyboard?
                    if (nc.modificationType == 16400)
                    {
                        // Update selection.
                        Main.frmMyDlg.SetNodeSelection();

                        return;
                    }

                    Main.frmMyDlg.UpdateUserInterface();
                    break;
            }
        }
    }
}

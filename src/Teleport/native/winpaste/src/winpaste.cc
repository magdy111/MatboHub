// winpaste.cc - the low level half of the Ctrl+V takeover, Windows only.
//
// The keyboard hook runs on its own thread with its own message loop. The
// decision to take over is made here, synchronously, with cheap Win32 and COM
// calls only: nothing calls into JavaScript while a keystroke is in flight.
// When the helper takes over it swallows the key, posts the job to JavaScript,
// and starts a 1.5 second watchdog. If JavaScript does not acknowledge, or
// calls reinject(), the helper sends a real Ctrl+V with SendInput, so the user
// never ends up with a paste that does nothing.
#include <node_api.h>
#include <windows.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <exdisp.h>
#include <shlwapi.h>
#include <atomic>
#include <string>
#include <vector>

namespace {

napi_env g_env = nullptr;
napi_threadsafe_function g_tsfn = nullptr;
std::atomic<bool> g_enabled{false};
std::atomic<bool> g_installed{false};
HHOOK g_hook = nullptr;
HANDLE g_thread = nullptr;
DWORD g_threadId = 0;
std::atomic<long long> g_nextId{0};
std::atomic<long long> g_pendingId{0};
std::atomic<unsigned long long> g_pendingAt{0};
std::atomic<unsigned long long> g_ignoreUntil{0};
std::atomic<bool> g_vDown{false};
const unsigned long long ACK_TIMEOUT_MS = 1500;
const unsigned long long REINJECT_GRACE_MS = 300;

struct Job {
  std::vector<std::wstring> files;
  std::wstring folder;
  std::wstring process;
  std::wstring windowClass;
  std::wstring focusClass;
  bool elevated = false;
  long long id = 0;
};

std::wstring Utf8ToWide(const std::string& s) {
  if (s.empty()) return std::wstring();
  int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0);
  std::wstring w(n, L'\0');
  MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), &w[0], n);
  return w;
}

std::string WideToUtf8(const std::wstring& w) {
  if (w.empty()) return std::string();
  int n = WideCharToMultiByte(CP_UTF8, 0, w.c_str(), (int)w.size(), nullptr, 0, nullptr, nullptr);
  std::string s(n, '\0');
  WideCharToMultiByte(CP_UTF8, 0, w.c_str(), (int)w.size(), &s[0], n, nullptr, nullptr);
  return s;
}

std::wstring ClassOf(HWND h) {
  wchar_t buf[256] = {0};
  if (h) GetClassNameW(h, buf, 255);
  return std::wstring(buf);
}

// Foreground process image name, and whether we were refused access (an
// elevated window: we cannot read it, and we never take those over).
bool ForegroundProcess(HWND fg, DWORD* pidOut, std::wstring* nameOut, bool* elevatedOut) {
  DWORD pid = 0;
  GetWindowThreadProcessId(fg, &pid);
  if (pidOut) *pidOut = pid;
  HANDLE h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
  if (!h) { if (elevatedOut) *elevatedOut = true; return false; }
  wchar_t path[MAX_PATH * 2] = {0};
  DWORD len = MAX_PATH * 2;
  bool ok = QueryFullProcessImageNameW(h, 0, path, &len) != 0;
  CloseHandle(h);
  if (!ok) { if (elevatedOut) *elevatedOut = true; return false; }
  if (nameOut) {
    const wchar_t* base = wcsrchr(path, L'\\');
    *nameOut = base ? base + 1 : path;
  }
  return true;
}

// The folder a real Explorer window is showing, via the same COM interface
// Explorer uses. Virtual locations (This PC, search results, an archive) give
// no file system path and are left to Explorer.
bool FolderOf(HWND target, std::wstring* out) {
  IShellWindows* sw = nullptr;
  if (FAILED(CoCreateInstance(CLSID_ShellWindows, nullptr, CLSCTX_ALL, IID_PPV_ARGS(&sw))) || !sw) return false;
  bool found = false;
  long count = 0;
  if (SUCCEEDED(sw->get_Count(&count))) {
    for (long i = 0; i < count && !found; i++) {
      VARIANT idx;
      VariantInit(&idx);
      idx.vt = VT_I4;
      idx.lVal = i;
      IDispatch* disp = nullptr;
      if (FAILED(sw->Item(idx, &disp)) || !disp) continue;
      HWND hw = nullptr;
      IServiceProvider* sp = nullptr;
      if (SUCCEEDED(disp->QueryInterface(IID_PPV_ARGS(&sp))) && sp) {
        IOleWindow* ow = nullptr;
        if (SUCCEEDED(sp->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&ow))) && ow) {
          ow->GetWindow(&hw);
          ow->Release();
        }
        sp->Release();
      }
      if (hw != target) { disp->Release(); continue; }
      IServiceProvider* sp2 = nullptr;
      IShellBrowser* sb = nullptr;
      IShellView* sv = nullptr;
      IFolderView* fv = nullptr;
      if (SUCCEEDED(disp->QueryInterface(IID_PPV_ARGS(&sp2))) && sp2) {
        if (SUCCEEDED(sp2->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&sb))) && sb) {
          if (SUCCEEDED(sb->QueryActiveShellView(&sv)) && sv) {
            if (SUCCEEDED(sv->QueryInterface(IID_PPV_ARGS(&fv))) && fv) {
              IPersistFolder2* pf = nullptr;
              if (SUCCEEDED(fv->GetFolder(IID_PPV_ARGS(&pf))) && pf) {
                LPITEMIDLIST pidl = nullptr;
                if (SUCCEEDED(pf->GetCurFolder(&pidl)) && pidl) {
                  wchar_t buf[MAX_PATH * 2] = {0};
                  if (SHGetPathFromIDListW(pidl, buf)) { *out = buf; found = true; }
                  CoTaskMemFree(pidl);
                }
                pf->Release();
              }
              fv->Release();
            }
            sv->Release();
          }
          sb->Release();
        }
        sp2->Release();
      }
      disp->Release();
    }
  }
  sw->Release();
  return found;
}

// Files on the clipboard. Text, images and virtual items are not ours.
bool ClipboardFiles(std::vector<std::wstring>* out) {
  if (!IsClipboardFormatAvailable(CF_HDROP)) return false;
  if (!OpenClipboard(nullptr)) return false;
  bool ok = false;
  HANDLE h = GetClipboardData(CF_HDROP);
  if (h) {
    HDROP drop = (HDROP)h;
    UINT n = DragQueryFileW(drop, 0xFFFFFFFF, nullptr, 0);
    for (UINT i = 0; i < n; i++) {
      UINT len = DragQueryFileW(drop, i, nullptr, 0);
      if (!len) continue;
      std::wstring p(len + 1, L'\0');
      if (DragQueryFileW(drop, i, &p[0], len + 1)) { p.resize(len); out->push_back(p); }
    }
    ok = !out->empty();
  }
  CloseClipboard();
  return ok;
}

void SendCtrlV() {
  g_ignoreUntil = GetTickCount64() + REINJECT_GRACE_MS;
  INPUT in[4] = {};
  in[0].type = INPUT_KEYBOARD; in[0].ki.wVk = VK_CONTROL;
  in[1].type = INPUT_KEYBOARD; in[1].ki.wVk = 'V';
  in[2].type = INPUT_KEYBOARD; in[2].ki.wVk = 'V'; in[2].ki.dwFlags = KEYEVENTF_KEYUP;
  in[3].type = INPUT_KEYBOARD; in[3].ki.wVk = VK_CONTROL; in[3].ki.dwFlags = KEYEVENTF_KEYUP;
  SendInput(4, in, sizeof(INPUT));
}

void CallJs(napi_env env, napi_value cb, void* ctx, void* data) {
  Job* job = (Job*)data;
  if (!env || !cb || !job) { delete job; return; }
  napi_value obj, arr, v;
  napi_create_object(env, &obj);
  napi_create_array(env, &arr);
  for (size_t i = 0; i < job->files.size(); i++) {
    napi_create_string_utf8(env, WideToUtf8(job->files[i]).c_str(), NAPI_AUTO_LENGTH, &v);
    napi_set_element(env, arr, (uint32_t)i, v);
  }
  napi_set_named_property(env, obj, "files", arr);
  napi_create_string_utf8(env, WideToUtf8(job->folder).c_str(), NAPI_AUTO_LENGTH, &v);
  napi_set_named_property(env, obj, "folder", v);
  napi_create_string_utf8(env, WideToUtf8(job->process).c_str(), NAPI_AUTO_LENGTH, &v);
  napi_set_named_property(env, obj, "processName", v);
  napi_create_string_utf8(env, WideToUtf8(job->windowClass).c_str(), NAPI_AUTO_LENGTH, &v);
  napi_set_named_property(env, obj, "windowClass", v);
  napi_create_string_utf8(env, WideToUtf8(job->focusClass).c_str(), NAPI_AUTO_LENGTH, &v);
  napi_set_named_property(env, obj, "focusClass", v);
  napi_get_boolean(env, job->elevated, &v);
  napi_set_named_property(env, obj, "elevated", v);
  napi_create_int64(env, job->id, &v);
  napi_set_named_property(env, obj, "ackId", v);
  napi_value global, undef;
  napi_get_global(env, &global);
  napi_get_undefined(env, &undef);
  napi_call_function(env, global, cb, 1, &obj, &undef);
  delete job;
}

void PostJob(Job* job) {
  if (!g_tsfn) { delete job; return; }
  if (napi_call_threadsafe_function(g_tsfn, job, napi_tsfn_nonblocking) != napi_ok) delete job;
}

// Everything the takeover decision needs, and nothing that can block for long.
bool BuildJob(HWND fg, Job* job) {
  DWORD pid = 0;
  bool elevated = false;
  if (!ForegroundProcess(fg, &pid, &job->process, &elevated)) { job->elevated = true; return false; }
  job->windowClass = ClassOf(fg);
  if (job->windowClass != L"CabinetWClass" && job->windowClass != L"ExploreWClass") return false;
  GUITHREADINFO gi = {0};
  gi.cbSize = sizeof(gi);
  if (GetGUIThreadInfo(pid, &gi) && gi.hwndFocus) {
    HWND f = gi.hwndFocus;
    for (int depth = 0; f && depth < 6; depth++) {
      std::wstring c = ClassOf(f);
      if (c == L"Edit" || c == L"RichEdit" || c == L"RichEdit20W" || c == L"RichEdit50W" ||
          c == L"EditBox" || c == L"SearchEditBox") { job->focusClass = c; return false; }
      if (f == fg) break;
      f = GetParent(f);
    }
  }
  if (!ClipboardFiles(&job->files)) return false;
  if (!FolderOf(fg, &job->folder)) return false;
  return true;
}

LRESULT CALLBACK HookProc(int code, WPARAM wParam, LPARAM lParam) {
  if (code != HC_ACTION) return CallNextHookEx(g_hook, code, wParam, lParam);
  KBDLLHOOKSTRUCT* k = (KBDLLHOOKSTRUCT*)lParam;
  bool down = (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN);
  bool up = (wParam == WM_KEYUP || wParam == WM_SYSKEYUP);
  if (k->vkCode != 'V') return CallNextHookEx(g_hook, code, wParam, lParam);
  if (GetTickCount64() < g_ignoreUntil) return CallNextHookEx(g_hook, code, wParam, lParam);
  if (up) { g_vDown = false; return CallNextHookEx(g_hook, code, wParam, lParam); }
  if (!down || g_vDown) return CallNextHookEx(g_hook, code, wParam, lParam);
  g_vDown = true;
  if (!g_enabled) return CallNextHookEx(g_hook, code, wParam, lParam);
  bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
  bool shift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
  bool alt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
  if (!ctrl || shift || alt) return CallNextHookEx(g_hook, code, wParam, lParam);
  HWND fg = GetForegroundWindow();
  if (!fg) return CallNextHookEx(g_hook, code, wParam, lParam);
  Job* job = new Job();
  if (!BuildJob(fg, job)) { delete job; return CallNextHookEx(g_hook, code, wParam, lParam); }
  job->id = ++g_nextId;
  g_pendingId = job->id;
  g_pendingAt = GetTickCount64();
  PostJob(job);
  return 1;  // swallow: JavaScript owns this paste now, or reinjects it
}

DWORD WINAPI HookThread(LPVOID) {
  CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
  g_hook = SetWindowsHookExW(WH_KEYBOARD_LL, HookProc, GetModuleHandleW(nullptr), 0);
  g_installed = g_hook != nullptr;
  SetTimer(nullptr, 1, 100, nullptr);  // watchdog tick
  MSG msg;
  while (GetMessageW(&msg, nullptr, 0, 0)) {
    if (msg.message == WM_TIMER && msg.hwnd == nullptr) {
      long long pending = g_pendingId.load();
      if (pending && GetTickCount64() - g_pendingAt.load() > ACK_TIMEOUT_MS) {
        g_pendingId = 0;
        SendCtrlV();  // nobody acknowledged: hand the paste back to Explorer
      }
      continue;
    }
    TranslateMessage(&msg);
    DispatchMessageW(&msg);
  }
  if (g_hook) { UnhookWindowsHookEx(g_hook); g_hook = nullptr; }
  g_installed = false;
  CoUninitialize();
  return 0;
}

napi_value JsInstall(napi_env env, napi_callback_info info) {
  size_t argc = 1;
  napi_value argv[1];
  napi_get_cb_info(env, info, &argc, argv, nullptr, nullptr);
  napi_value cb = nullptr;
  if (argc < 1 || napi_typeof(env, argv[0], nullptr) != napi_ok) {
    napi_throw_type_error(env, nullptr, "install(callback) needs a function");
    return nullptr;
  }
  cb = argv[0];
  if (g_installed) return nullptr;
  napi_value name;
  napi_create_string_utf8(env, "winpaste", NAPI_AUTO_LENGTH, &name);
  if (!g_tsfn) {
    if (napi_create_threadsafe_function(env, cb, nullptr, name, 0, 1, nullptr, nullptr, nullptr, CallJs, &g_tsfn) != napi_ok) {
      napi_throw_error(env, nullptr, "could not create the hand off channel");
      return nullptr;
    }
  }
  g_env = env;
  g_thread = CreateThread(nullptr, 0, HookThread, nullptr, 0, &g_threadId);
  if (!g_thread) { napi_throw_error(env, nullptr, "could not start the hook thread"); return nullptr; }
  for (int i = 0; i < 100 && !g_installed; i++) Sleep(10);
  if (!g_installed) { napi_throw_error(env, nullptr, "the keyboard hook was refused"); return nullptr; }
  return nullptr;
}

napi_value JsUninstall(napi_env, napi_callback_info) {
  if (g_threadId) PostThreadMessageW(g_threadId, WM_QUIT, 0, 0);
  if (g_thread) { WaitForSingleObject(g_thread, 2000); CloseHandle(g_thread); g_thread = nullptr; }
  g_threadId = 0;
  g_enabled = false;
  g_pendingId = 0;
  return nullptr;
}

napi_value JsSetEnabled(napi_env env, napi_callback_info info) {
  size_t argc = 1;
  napi_value argv[1];
  napi_get_cb_info(env, info, &argc, argv, nullptr, nullptr);
  bool on = false;
  if (argc >= 1) napi_get_value_bool(env, argv[0], &on);
  g_enabled = on;
  return nullptr;
}

// ack(id): the transfer started, the key stays swallowed.
napi_value JsAck(napi_env env, napi_callback_info info) {
  size_t argc = 1;
  napi_value argv[1];
  napi_get_cb_info(env, info, &argc, argv, nullptr, nullptr);
  int64_t id = 0;
  if (argc >= 1) napi_get_value_int64(env, argv[0], &id);
  if (g_pendingId.load() == id) g_pendingId = 0;
  return nullptr;
}

// reinject(id): anything failed, so send a real Ctrl+V and forget the job.
napi_value JsReinject(napi_env env, napi_callback_info info) {
  size_t argc = 1;
  napi_value argv[1];
  napi_get_cb_info(env, info, &argc, argv, nullptr, nullptr);
  int64_t id = 0;
  if (argc >= 1) napi_get_value_int64(env, argv[0], &id);
  if (!id || g_pendingId.load() == id) { g_pendingId = 0; SendCtrlV(); }
  return nullptr;
}

napi_value JsStatus(napi_env env, napi_callback_info) {
  napi_value o, v;
  napi_create_object(env, &o);
  napi_get_boolean(env, g_installed.load(), &v);
  napi_set_named_property(env, o, "installed", v);
  napi_get_boolean(env, g_enabled.load(), &v);
  napi_set_named_property(env, o, "enabled", v);
  napi_create_int64(env, g_pendingId.load(), &v);
  napi_set_named_property(env, o, "pending", v);
  return o;
}

napi_value Init(napi_env env, napi_value exports) {
  napi_property_descriptor d[] = {
    {"install", nullptr, JsInstall, nullptr, nullptr, nullptr, napi_default, nullptr},
    {"uninstall", nullptr, JsUninstall, nullptr, nullptr, nullptr, napi_default, nullptr},
    {"setEnabled", nullptr, JsSetEnabled, nullptr, nullptr, nullptr, napi_default, nullptr},
    {"ack", nullptr, JsAck, nullptr, nullptr, nullptr, napi_default, nullptr},
    {"reinject", nullptr, JsReinject, nullptr, nullptr, nullptr, napi_default, nullptr},
    {"status", nullptr, JsStatus, nullptr, nullptr, nullptr, napi_default, nullptr},
  };
  napi_define_properties(env, exports, sizeof(d) / sizeof(d[0]), d);
  return exports;
}

}  // namespace

NAPI_MODULE(NODE_GYP_MODULE_NAME, Init)

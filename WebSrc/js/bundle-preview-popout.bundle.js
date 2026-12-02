(()=>{var Zt=class{constructor(){this.currentLanguage="en-US",this.loadedLanguages={},this.fallbackLanguage="en-US",this.pendingRequests={}}async init(){try{await this.loadLanguage(this.fallbackLanguage)}catch(o){console.error("[Translator] Critical: Failed to load fallback language.",o)}let n=typeof window.__F76_BOOT_LANGUAGE=="string"?window.__F76_BOOT_LANGUAGE:"",i=n&&n!=="auto"?n:this.detectLanguage();if(i!==this.fallbackLanguage)try{await this.loadLanguage(i),this.currentLanguage=i}catch(o){console.warn("[Translator] Failed to load detected language, sticking to fallback.",o)}this.applyDocumentLanguage()}applyDocumentLanguage(){if(typeof document>"u"||!document.documentElement)return;let n=String(this.currentLanguage||this.fallbackLanguage);document.documentElement.lang=n==="template-LANG"?this.fallbackLanguage:n}async setLanguage(n){if(n&&(n==="auto"&&(n=this.detectLanguage()),!(this.currentLanguage===n&&this.loadedLanguages[n]))){console.log(`[Translator] Switching to ${n}...`);try{await this.loadLanguage(n),this.currentLanguage=n,console.log(`[Translator] Language set to ${n}`)}catch{console.error(`[Translator] Failed to load ${n}, falling back to ${this.fallbackLanguage}`),this.currentLanguage=this.fallbackLanguage}this.applyDocumentLanguage()}}loadLanguage(n){return this.loadedLanguages[n]?Promise.resolve(this.loadedLanguages[n]):new Promise((i,o)=>{if(this.pendingRequests[n]={resolve:i,reject:o},window.chrome&&window.chrome.webview){console.log(`[Translator] Requesting ${n} from backend...`);let t=0,a=10;window.chrome.webview.postMessage({type:"LOAD_LANGUAGE",lang:n});let r=setInterval(()=>{if(!this.pendingRequests[n]){clearInterval(r);return}t++,t>=a?(clearInterval(r),this.pendingRequests[n]&&(console.warn(`[Translator] Timeout loading ${n} after ${a} attempts`),delete this.pendingRequests[n],o(new Error("Timeout")))):(console.log(`[Translator] Retry ${t}/${a} for ${n}...`),window.chrome.webview.postMessage({type:"LOAD_LANGUAGE",lang:n}))},500)}else console.warn("[Translator] No backend detected, trying fetch fallback..."),fetch(`locales/${n}.json`).then(t=>t.json()).then(t=>{this.loadedLanguages[n]=t,delete this.pendingRequests[n],i(t)}).catch(o)})}receiveLanguageContent(n,i,o){let t=this.pendingRequests[n];t&&(o?(console.error(`[Translator] Backend reported error for ${n}:`,o),t.reject(new Error(o))):(this.loadedLanguages[n]=i,t.resolve(i)),delete this.pendingRequests[n])}detectLanguage(){let n=navigator.language||navigator.userLanguage||"en-US";return n.startsWith("en")?"en-US":n.startsWith("ja")?"ja-JP":n.startsWith("fr")?"fr-FR":n.startsWith("de")?"de-DE":n.startsWith("es")?"es-ES":n.startsWith("it")?"it-IT":n.startsWith("pl")?"pl-PL":n.startsWith("ru")?"ru-RU":n.startsWith("pt")?"pt-BR":n.startsWith("zh")?n.toLowerCase().includes("tw")||n.toLowerCase().includes("hk")?"zh-TW":"zh-CN":n.startsWith("ko")?"ko-KR":"en-US"}t(n,...i){let o=null;return this.loadedLanguages[this.currentLanguage]&&(o=this.loadedLanguages[this.currentLanguage][n]),!o&&this.loadedLanguages[this.fallbackLanguage]&&(o=this.loadedLanguages[this.fallbackLanguage][n]),o||(o=n),i.length>0&&i.forEach((t,a)=>{o=o.split(`{${a}}`).join(String(t))}),o}},Oe=new Zt;var lt=null,Tt=null;function ct(e){return String(e??"").replace(/&/g,"&amp;").replace(/</g,"&lt;").replace(/>/g,"&gt;").replace(/"/g,"&quot;")}function qi(e){let n=String(e??""),i=/["'«「]([^"'»」]+)["'»」]/g,o=0,t,a=[];for(;(t=i.exec(n))!==null;)t.index>o&&a.push(ct(n.slice(o,t.index))),a.push(`<code>${ct(t[1])}</code>`),o=t.index+t[0].length;return o<n.length&&a.push(ct(n.slice(o))),a.join("").replace(/\n/g,"<br>")}function Vi(e){return!Array.isArray(e)||e.length===0?[]:e.map(n=>{if(n==null)return null;if(typeof n=="string"||typeof n=="number"){let o=String(n);return{value:o,label:o}}let i=String(n.value??n.id??n.key??"");return i?{value:i,label:String(n.label??n.name??i)}:null}).filter(Boolean)}function zn(e=!1){let n=lt,i=Tt;lt=null,Tt=null;try{i?.()}catch{}let o=document.getElementById("confirm-modal");o&&o.classList.remove("active","confirm-modal--compact");let t=document.getElementById("confirm-alt");t&&(t.hidden=!0);let a=document.getElementById("confirm-prompt-clear");a&&(a.hidden=!0);let r=document.getElementById("confirm-prompt-select");if(r&&(r.hidden=!0,r.innerHTML=""),n)try{n(e)}catch{}}function Hn(e={}){return new Promise(n=>{let i=document.getElementById("confirm-modal"),o=document.getElementById("confirm-title"),t=document.getElementById("confirm-message"),a=document.getElementById("confirm-icon"),r=document.getElementById("confirm-ok"),s=document.getElementById("confirm-cancel"),c=document.getElementById("confirm-alt"),f=document.getElementById("confirm-close-top"),l=document.getElementById("confirm-prompt-wrap"),p=document.getElementById("confirm-prompt-input"),h=document.getElementById("confirm-prompt-clear"),g=document.getElementById("confirm-prompt-label"),u=document.getElementById("confirm-prompt-select"),w=l?.querySelector(".confirm-prompt-field");if(!i||!o||!t||!r||!s){console.warn("[appConfirm] #confirm-modal elements missing"),n(!1);return}zn(!1);let y=window._t,k=!!e.danger,b=Vi(e.choices),T=b.length>0,m=!!e.prompt||T;i.classList.toggle("confirm-modal--compact",!!e.compact),o.textContent=e.title??"Confirmation",t.innerHTML=qi(e.message??""),t.style.whiteSpace="normal",t.hidden=m&&!e.message;let x=()=>{h&&(h.hidden=!m||T||!p?.value)};if(l&&p){if(m)if(l.hidden=!1,g&&(g.textContent=e.promptLabel||"",g.hidden=!e.promptLabel,g.setAttribute("for",T?"confirm-prompt-select":"confirm-prompt-input")),T&&u){w&&(w.hidden=!0),p.value="",u.hidden=!1,u.innerHTML=b.map(H=>`<option value="${ct(H.value)}">${ct(H.label)}</option>`).join("");let N=e.defaultValue!=null?String(e.defaultValue):b[0].value;u.value=b.some(H=>H.value===N)?N:b[0].value}else w&&(w.hidden=!1),u&&(u.hidden=!0,u.innerHTML=""),p.value=e.defaultValue??"",p.placeholder=e.placeholder??"",p.maxLength=e.maxLength||120;else l.hidden=!0,p.value="",w&&(w.hidden=!1),u&&(u.hidden=!0,u.innerHTML="");x()}r.textContent=e.okText??e.confirmLabel??"OK",s.textContent=e.cancelText??e.cancelLabel??(typeof y=="function"?y("cancel"):"Cancel"),f&&f.setAttribute("aria-label",s.textContent);let I=!!(c&&e.altText&&!m);c&&(c.hidden=!I,c.textContent=I?e.altText:""),a&&a.setAttribute("data-lucide",k?"trash-2":m?"pencil":"help-circle");let A=document.activeElement,$=()=>{r.removeEventListener("click",D),s.removeEventListener("click",q),c&&c.removeEventListener("click",j),f&&f.removeEventListener("click",q),i.removeEventListener("click",S),document.removeEventListener("keydown",C),p&&(p.removeEventListener("keydown",z),p.removeEventListener("input",O)),h&&h.removeEventListener("click",J)},R=N=>{if(lt===n){lt=null,Tt=null,i.classList.remove("active","confirm-modal--compact"),l&&(l.hidden=!0),w&&(w.hidden=!1),u&&(u.hidden=!0,u.innerHTML=""),t&&(t.hidden=!1),c&&(c.hidden=!0),h&&(h.hidden=!0),$(),n(N);try{A&&typeof A.focus=="function"&&A.focus()}catch{}}},D=()=>{if(m){if(T){let H=(u?.value??"").trim();if(!H){try{u?.focus()}catch{}return}R(H);return}let N=(p?.value??"").trim();if(!N){try{p?.focus()}catch{}return}R(N);return}R(!0)},q=()=>R(m?null:!1),j=()=>R("alt"),S=N=>{N.target===i&&R(m?null:!1)},C=N=>{N.key==="Escape"&&(N.preventDefault(),R(m?null:!1))},z=N=>{N.key==="Enter"&&(N.preventDefault(),D())},O=()=>x(),J=N=>{if(N.preventDefault(),!!p){p.value="",x();try{p.focus()}catch{}}};if(lt=n,Tt=$,r.addEventListener("click",D),s.addEventListener("click",q),I&&c.addEventListener("click",j),f&&f.addEventListener("click",q),i.addEventListener("click",S),document.addEventListener("keydown",C),m&&!T&&p&&(p.addEventListener("keydown",z),p.addEventListener("input",O)),m&&h&&h.addEventListener("click",J),i.classList.add("active"),window.lucide)try{a&&a.parentElement?.querySelectorAll("svg").forEach(N=>N.remove()),window.lucide.createIcons({nodes:[i]})}catch{}try{m&&T&&u?u.focus():m&&p?(p.focus(),p.select()):r.focus()}catch{}})}function Gi(e={}){return Hn({...e,prompt:!0,title:e.title??(typeof window._t=="function"?window._t("new_preset"):"Name"),message:e.message??"",okText:e.okText??(typeof window._t=="function"&&window._t("ok")||"OK"),cancelText:e.cancelText??(typeof window._t=="function"?window._t("cancel"):"Cancel")})}function Wn(){window.appConfirm=Hn,window.appPrompt=Gi,window.dismissAppConfirm=()=>zn(!1)}function v(e){return String(e??"").replace(/&/g,"&amp;").replace(/</g,"&lt;").replace(/>/g,"&gt;").replace(/"/g,"&quot;").replace(/'/g,"&#39;")}function E(e){return v(e).replace(/`/g,"&#96;")}function Jt(e){return String(e??"").replace(/\\/g,"\\\\").replace(/'/g,"\\'").replace(/\r/g,"\\r").replace(/\n/g,"\\n")}var Qt="default",dt=[{id:"default",label:null,css:"'JetBrains Mono', Consolas, monospace"},{id:"consolas",label:"Consolas",css:"Consolas, monospace"},{id:"cascadia-mono",label:"Cascadia Mono",css:"'Cascadia Mono', Consolas, monospace"},{id:"cascadia-code",label:"Cascadia Code",css:"'Cascadia Code', Consolas, monospace"},{id:"courier-new",label:"Courier New",css:"'Courier New', monospace"},{id:"lucida-console",label:"Lucida Console",css:"'Lucida Console', monospace"},{id:"inter",label:"Inter",css:"'Inter', sans-serif"},{id:"roboto-condensed",label:"Roboto Condensed",css:"'Roboto Condensed', sans-serif"}];function en(e){let n=Math.round(Number(e));return Number.isFinite(n)?Math.min(28,Math.max(9,n)):12}function tn(e){let n=String(e??"").trim().toLowerCase();return dt.some(i=>i.id===n)?n:Qt}function qn(e){if(e.label)return e.label;let n=typeof window._t=="function"?window._t("config_editor_font_default"):"";return n&&n!=="config_editor_font_default"?n:"Default (JetBrains Mono)"}function ut(e=window.app?.realData?.managerSettings){return{size:en(e?.configEditorFontSize??12),family:tn(e?.configEditorFontFamily)}}function Ft(e,n=ut()){if(!e)return;let i=dt.find(o=>o.id===tn(n.family))||dt[0];e.style.setProperty("--cfg-editor-font-size",`${en(n.size)}px`),e.style.setProperty("--cfg-editor-font-family",i.css)}var Lt=null;function Vn(e){let n=en(e.size),i=tn(e.family),o=window.app?.realData?.managerSettings;o&&(o.configEditorFontSize=n,o.configEditorFontFamily=i),Lt&&clearTimeout(Lt),Lt=setTimeout(()=>{Lt=null,window.chrome?.webview?.postMessage({type:"SAVE_CONFIG_EDITOR_FONT",fontSize:n,fontFamily:i})},400)}var je=(e,n)=>{let i=typeof window._t=="function"?window._t(e):"";return i&&i!==e?i:n};function Gn(e,{idPrefix:n,getFont:i,onStep:o,onFamily:t,onReset:a,isSuspended:r=()=>!1}){if(!e)return{close(){},destroy(){}};let s=null,c=()=>{s&&(s.remove(),s=null,e.setAttribute("aria-expanded","false"),document.removeEventListener("mousedown",f,!0),document.removeEventListener("keydown",l,!0))},f=g=>{s&&(s.contains(g.target)||e.contains(g.target)||g.target?.closest?.(".themed-select-menu")||c())},l=g=>{if(g.key!=="Escape"||!s||r()||document.querySelector(".themed-select-menu"))return;let u=s.querySelector(`#${n}-hint`);if(u&&!u.hidden){g.preventDefault(),g.stopPropagation(),u.hidden=!0;let w=s.querySelector(`#${n}-info`);w?.setAttribute("aria-expanded","false"),w?.classList.remove("active");return}g.preventDefault(),g.stopPropagation(),c(),e.focus()},p=()=>{let g=i();s=document.createElement("div"),s.className="config-font-popover",s.setAttribute("role","dialog"),s.setAttribute("aria-label",je("config_editor_font","Editor Font"));let u=je("config_editor_font_hint","Tip: Ctrl + Mouse Wheel in the editor changes the size. Ctrl + 0 resets it.");s.innerHTML=`
            <div class="config-font-head">
                <h3>${v(je("config_editor_font","Editor Font"))}</h3>
                <div class="config-font-info-wrap">
                    <button type="button" class="config-font-info" id="${n}-info" aria-expanded="false" aria-controls="${n}-hint" aria-label="${E(u)}">
                        <i data-lucide="info"></i>
                    </button>
                    <div class="config-font-hint" id="${n}-hint" role="tooltip" hidden>${v(u)}</div>
                </div>
            </div>
            <span class="config-font-label">${v(je("config_editor_font_size_label","Font Size"))}</span>
            <div class="config-font-stepper">
                <button type="button" data-font-step="-1" aria-label="-"><i data-lucide="minus"></i></button>
                <span id="${n}-size-value" class="config-font-value">${g.size}px</span>
                <button type="button" data-font-step="1" aria-label="+"><i data-lucide="plus"></i></button>
            </div>
            <label class="config-font-label" for="${n}-family">${v(je("config_editor_font_family_label","Font"))}</label>
            <select id="${n}-family" class="tweak-select">
                ${dt.map(m=>`<option value="${E(m.id)}" ${m.id===g.family?"selected":""}>${v(qn(m))}</option>`).join("")}
            </select>
            <div class="config-font-actions">
                <button type="button" class="btn-popup secondary" id="${n}-reset">${v(je("config_editor_font_reset","Reset"))}</button>
            </div>`,e.parentElement.appendChild(s);let w=e.getBoundingClientRect(),y=e.parentElement.getBoundingClientRect();s.style.top=`${w.bottom-y.top+6}px`,s.style.right=`${Math.max(0,y.right-w.right)}px`;try{window.lucide?.createIcons({nodes:[s]})}catch{}let k=s.querySelector(`#${n}-info`),b=s.querySelector(`#${n}-hint`),T=m=>{!b||!k||(b.hidden=!m,k.setAttribute("aria-expanded",String(m)),k.classList.toggle("active",m))};k?.addEventListener("click",m=>{m.stopPropagation(),T(!!b?.hidden)}),s.addEventListener("click",m=>{!b||b.hidden||m.target.closest(`#${n}-info, #${n}-hint`)||T(!1)}),s.querySelectorAll("[data-font-step]").forEach(m=>{m.addEventListener("click",()=>o(Number(m.dataset.fontStep)))}),s.querySelector(`#${n}-family`)?.addEventListener("change",m=>t(m.target.value)),s.querySelector(`#${n}-reset`)?.addEventListener("click",()=>a()),e.setAttribute("aria-expanded","true"),document.addEventListener("mousedown",f,!0),document.addEventListener("keydown",l,!0)},h=()=>{s?c():p()};return e.addEventListener("click",h),{close:c,destroy(){c(),e.removeEventListener("click",h)}}}var Xn=Math.floor(Math.random()*1e9);function Yn(e){return e==="missing_edit"?window._t("bundle_preview_edit_missing"):e==="missing_save"?window._t("bundle_preview_save_missing"):e==="outside_workspace"?window._t("bundle_preview_edit_outside"):e?window._t("bundle_preview_edit_failed",e):""}function Mt({idPrefix:e,name:n,meta:i,text:o,truncated:t,showPopout:a}){return`
        <div class="ba2-text-view" data-ba2-text-view>
            <div class="ba2-preview-header ba2-text-header">
                <div class="ba2-text-title">
                    <div class="ba2-preview-name">${v(n)}</div>
                    ${i?`<div class="ba2-preview-meta">${v(i)}</div>`:""}
                </div>
                <div class="ba2-text-tools">
                    <span class="ba2-text-dirty" data-text-dirty hidden title="${E(window._t("bundle_preview_unsaved"))}"></span>
                    <button type="button" class="ba2-preview-tool ba2-preview-tool--primary" data-text-action="save" disabled title="${E(window._t("config_editor_save_tooltip"))}">
                        <i data-lucide="save"></i><span>${v(window._t("bundle_preview_save"))}</span>
                    </button>
                    <button type="button" class="ba2-preview-tool" data-text-action="discard" hidden>
                        <span>${v(window._t("bundle_preview_discard"))}</span>
                    </button>
                    <div class="ba2-text-font-wrap">
                        <button type="button" class="ba2-preview-tool ba2-preview-tool--icon" id="${e}-btn" aria-haspopup="dialog" aria-expanded="false" title="${E(window._t("config_editor_font"))}">
                            <i data-lucide="type"></i>
                        </button>
                    </div>
                    ${a?`
                    <button type="button" class="ba2-preview-tool ba2-preview-tool--icon" data-preview-popout title="${E(window._t("bundle_preview_popout"))}">
                        <i data-lucide="external-link"></i>
                    </button>`:""}
                </div>
            </div>
            ${t?`<div class="ba2-preview-note" data-text-truncated>${v(window._t("preview_truncated"))}</div>`:""}
            <div class="ba2-text-body">
                <textarea class="ba2-text-editor" data-text-edit spellcheck="false" wrap="off" readonly>${v(o||"")}</textarea>
            </div>
        </div>
    `}function jn(e,{idPrefix:n,target:i,post:o,confirm:t,onDirtyChange:a,onStatus:r,onPopout:s,initialEdit:c=null}){let f=e?.querySelector("[data-ba2-text-view]");if(!f)return null;let l=f.querySelector("[data-text-edit]"),p=f.querySelector("[data-text-dirty]"),h=f.querySelector('[data-text-action="save"]'),g=f.querySelector('[data-text-action="discard"]'),u=f.querySelector("[data-text-truncated]"),w=!1,y=!1,k=!1,b=!1,T="",m="utf8",x="lf",I=0,A=0,$=!1,R=ut();Ft(f,R);let D=()=>{p&&(p.hidden=!$),h&&(h.disabled=!k||b||y||!$),g&&(g.hidden=!$),l&&(l.readOnly=!k||b||w)},q=L=>{$!==L&&($=L,D(),a?.($))},j=()=>{w||!i||k||b||(w=!0,D(),I=++Xn,o({type:"BUNDLE_LOAD_TEXT_EDIT",source:i.source,mode:i.mode,path:i.path,requestId:I}))},S=()=>{!k||b||y||!$||!i||!l||(y=!0,D(),A=++Xn,o({type:"BUNDLE_SAVE_TEXT_EDIT",archive:i.archive,path:i.entryPath,text:l.value,encoding:m,eol:x,requestId:A}))},C=async()=>{!$||!l||t&&!await t(window._t("bundle_preview_unsaved_confirm"))||(l.value=T,q(!1))},z=L=>{let V=R;R=ut({configEditorFontSize:L.size,configEditorFontFamily:L.family}),Ft(f,R),(V.size!==R.size||V.family!==R.family)&&Vn(R);let G=document.getElementById(`${n}-size-value`);G&&(G.textContent=`${R.size}px`)},O=L=>{let V=L===0?12:R.size+L;z({...R,size:V})},J=Gn(f.querySelector(`#${n}-btn`),{idPrefix:n,getFont:()=>R,onStep:O,onFamily:L=>z({...R,family:L}),onReset:()=>z({size:12,family:Qt})}),N=L=>{L.ctrlKey&&(L.preventDefault(),L.deltaY&&O(L.deltaY<0?1:-1))},H=L=>{if(!(L.ctrlKey||L.metaKey)||L.altKey||!f.contains(document.activeElement))return;let V=L.key;if(V==="s"||V==="S"){L.preventDefault(),L.stopPropagation(),S();return}let G=null;V==="="||V==="+"?G=1:V==="-"||V==="_"?G=-1:V==="0"&&(G=0),G!==null&&(L.preventDefault(),L.stopPropagation(),O(G))},Y=()=>q(l.value!==T),W=L=>{if(L.key!=="Tab"||L.ctrlKey||L.altKey||L.metaKey)return;L.preventDefault();let V=l.selectionStart,G=l.selectionEnd;l.setRangeText("	",V,G,"end"),Y()},X=f.querySelector(".ba2-text-body");if(X?.addEventListener("wheel",N,{passive:!1}),document.addEventListener("keydown",H,!0),l?.addEventListener("input",Y),l?.addEventListener("keydown",W),h?.addEventListener("click",S),g?.addEventListener("click",()=>{C()}),f.querySelector("[data-preview-popout]")?.addEventListener("click",()=>s?.()),c&&l){T=c.original,m=c.encoding,x=c.eol,k=!0,l.value=c.value,l.readOnly=!1,u&&(u.hidden=!0),D(),Y(),l.scrollTop=c.scrollTop||0;let L=c.selectionStart??0,V=c.selectionEnd??L;try{l.setSelectionRange(L,V)}catch{}}else D(),j();return{isDirty:()=>$,isEditing:()=>k,getEditState:()=>k&&l?{original:T,value:l.value,encoding:m,eol:x,scrollTop:l.scrollTop,selectionStart:l.selectionStart,selectionEnd:l.selectionEnd}:null,applyFont(L){R=ut({configEditorFontSize:L.size,configEditorFontFamily:L.family}),Ft(f,R);let V=document.getElementById(`${n}-size-value`);V&&(V.textContent=`${R.size}px`)},handleMessage(L){if(L?.type==="BUNDLE_TEXT_EDIT_CONTENT"&&I&&L.requestId===I){if(I=0,w=!1,L.error)return L.error==="too_large"?(b=!0,u&&(u.hidden=!1,u.textContent=window._t("bundle_preview_edit_too_large")),D(),!0):(D(),r?.("error",Yn(L.error)),!0);if(T=L.text||"",m=L.encoding||"utf8",x=L.eol||"lf",k=!0,l){l.value=T,l.scrollTop=0;try{l.setSelectionRange(0,0)}catch{}}return u&&(u.hidden=!0),q(!1),D(),!0}return(L?.type==="BUNDLE_TEXT_EDIT_SAVED"||L?.type==="BUNDLE_TEXT_EDIT_SAVE_FAILED")&&A&&L.requestId===A?(A=0,y=!1,L.type==="BUNDLE_TEXT_EDIT_SAVE_FAILED"?(D(),r?.("error",Yn(L.error)),!0):(T=l.value,q(!1),D(),!0)):!1},destroy(){J.destroy(),X?.removeEventListener("wheel",N),document.removeEventListener("keydown",H,!0)}}}function ii(e){return e==="unsupported"?window._t("preview_unsupported_format"):e==="hkx_behavior"?window._t("preview_hkx_behavior"):e==="hkx_character"?window._t("preview_hkx_character"):e==="hkx_project"?window._t("preview_hkx_project"):e==="hkx_not_clip"?window._t("preview_hkx_not_clip"):e==="hkx_no_skeleton"?window._t("preview_hkx_no_skeleton"):e==="not_swf"||e==="swf_parse"||e==="swf_decompress"?window._t("preview_swf_failed"):window._t("preview_unavailable")}function we(e){let n=Number(e)||0;return n<1024?`${n} B`:n<1024*1024?`${(n/1024).toFixed(1)} KB`:`${(n/(1024*1024)).toFixed(1)} MB`}function Ki(e,n,i,o){let t=i?e.getOverlaySourceSize(i):void 0;return t?we(t):o&&!n.size?"\u2014":we(n.size)}function rn(e){return String(e||"").replace(/\\/g,"/").toLowerCase()}function oi(e){let n=e.files.reduce((i,o)=>i+(o.added?0:1),0);for(let i of Object.keys(e.folders))n+=oi(e.folders[i]);return e.totalFiles=n,n}function ai(e,n){let i=0;for(let o of e.files)o.added||n.has(rn(o.fullPath))&&i++;for(let o of Object.keys(e.folders))i+=ai(e.folders[o],n);return i}function nn(e,n){return e?n===0?{checked:!1,indeterminate:!1}:n===e?{checked:!0,indeterminate:!1}:{checked:!1,indeterminate:!0}:{checked:!1,indeterminate:!1}}function Xi(e){return e.getStagedBa2Sources().length===0&&e.selectedFolders.size>0&&e.selectedMods.size===0&&e.externalFiles.size===0?window._t("file_entry_folders_only"):window._t("file_entry_expand_ba2")}function Yi(e,n){let i=e.normalizeArchiveKey(n),{replaced:o,added:t}=e.getOverlayCounts(i),a="";return o>0&&(a+=`<div class="staged-partial-badge staged-replaced-badge">${v(window._t("bundle_replaced_count",o))}</div>`),t>0&&(a+=`<div class="staged-partial-badge staged-replaced-badge staged-added-badge">${v(window._t("bundle_added_count",t))}</div>`),a}function Zn(e,n){let i=e.normalizeArchiveKey(n),o=Yi(e,n),t=e.ba2TotalPaths.get(i);if(!t)return o;let a=e.getSelectedCount(i);return a>=t?o:`<div class="staged-partial-badge">${v(window._t("staged_partial_files",a,t))}</div>${o}`}function ln(e){let n={folders:{},files:[]};for(let i of e){let o=String(i.path||""),t=o.split("/").filter(Boolean);if(t.length===0)continue;let a=n;for(let r=0;r<t.length-1;r++){let s=t[r];a.folders[s]||(a.folders[s]={folders:{},files:[]}),a=a.folders[s]}a.files.push({name:t[t.length-1],size:i.unpackedSize,fullPath:o,added:!!i.added})}return oi(n),n}function cn(e,n){return n?e.toLowerCase().includes(n.toLowerCase()):!0}function dn(e,n,i,o=0,t=!1){let a=i.inspectorFilter||"",r=i.inspectorExpandedDirs||new Set,s=t?"":i.getArchiveSelectionKey(),c=t?new Set:i.getSelectionForArchive(s),f=Object.keys(e.folders).sort((u,w)=>u.localeCompare(w)),l=[...e.files].sort((u,w)=>u.name.localeCompare(w.name)),p=8+o*14,h="";for(let u of f){let w=e.folders[u],y=n?`${n}/${u}`:u,k=r.has(y),b="";if((k||a)&&(b=dn(w,y,i,o+1,t),!b&&a))continue;let T=w.totalFiles??0,m=ai(w,c),x=nn(T,m),I=t?"":`
                    <input type="checkbox" class="ba2-tree-check ba2-tree-folder-check"
                        data-check-type="folder"
                        data-folder-path="${E(y)}"
                        ${x.checked?"checked":""}
                        ${x.indeterminate?'data-indeterminate="true"':""}>`;h+=`
            <div class="ba2-tree-folder${k?" ba2-tree-folder--expanded":""}" data-folder-path="${E(y)}">
                <div class="ba2-tree-row ba2-tree-folder-row${t?" ba2-tree-row--readonly":""}" style="padding-left: ${p}px">
                    ${I}
                    <button type="button" class="ba2-tree-folder-btn" data-folder-path="${E(y)}">
                        <i data-lucide="chevron-right" class="ba2-tree-chevron"></i>
                        <i data-lucide="folder" class="ba2-tree-folder-icon"></i>
                        <span>${v(u)}</span>
                    </button>
                </div>
                ${k?`<div class="ba2-tree-children">${b}</div>`:""}
            </div>
        `}let g=!t&&i.inspectedBa2Path&&i.selectedFolders.size>0?i.getFolderOverrides():null;for(let u of l){if(!cn(u.fullPath,a))continue;let w=rn(u.fullPath),y=t?"":i.getReplacement(s,w),k=!!u.added||!!y&&i.isOverlayAddition(s,w),b=!y&&!k&&g&&g.get(w)||"",T=c.has(w)||!!y||k,m=t?"":`
                <input type="checkbox" class="ba2-tree-check ba2-tree-file-check"
                    data-check-type="file"
                    data-file-path="${E(w)}"
                    ${T?"checked":""}
                    ${y||k?"disabled":""}>`,x=!t&&i.previewPath===w,I="",A="";k&&y?(I=window._t("bundle_added_from",y),A=window._t("bundle_added_badge")):y?(I=window._t("bundle_replaced_from",y),A=window._t("bundle_replaced_badge")):b&&(I=window._t("bundle_overridden_by_folder",b),A=window._t("bundle_replaced_badge"));let $=I?`<span class="ba2-tree-replaced-badge${k?" ba2-tree-added-badge":""}" title="${E(I)}">${v(A)}</span>`:"";h+=`
            <div class="ba2-tree-row ba2-tree-file${t?" ba2-tree-row--readonly":""}${x?" ba2-tree-file--previewing":""}${I?" ba2-tree-file--replaced":""}${k?" ba2-tree-file--added":""}" data-preview-path="${E(w)}" style="padding-left: ${p}px">
                ${m}
                <i data-lucide="${Ji(u.name)}" class="ba2-tree-file-icon"></i>
                <span class="ba2-tree-file-name">${v(u.name)}</span>
                ${$}
                <span class="ba2-tree-file-size">${v(Ki(i,u,y,k))}</span>
            </div>
        `}return h}function ji(e){let n=e.inspectedBa2Path?e.normalizeArchiveKey(e.inspectedBa2Path):"",i="";for(let t of e.selectedMods){let a=e.resolveArchivePath(t),r=e.normalizeArchiveKey(a);if(n&&r===n&&e.inspectedBa2Path)continue;let s=n&&r===n?" file-entry-staged-item--active":"",c=Zn(e,a);i+=`
            <div class="file-entry-staged-item file-entry-staged-ba2 bundle-staged-item bundle-staged-item--internal staged-item staged-item-internal${s}" data-path="${E(a)}">
                <i data-lucide="package" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${v(t.split("/").pop())}</div>
                    <div class="bundle-staged-item-meta">${window._t("internal_mod")}</div>
                    ${c}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${E(t)}" data-type="internal" title="${E(window._t("remove_button"))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `}for(let t of e.externalFiles){let a=e.normalizeArchiveKey(t);if(n&&a===n&&e.inspectedBa2Path)continue;let r=n&&a===n?" file-entry-staged-item--active":"",s=Zn(e,t);i+=`
            <div class="file-entry-staged-item file-entry-staged-ba2 bundle-staged-item bundle-staged-item--external staged-item staged-item-external${r}" data-path="${E(t)}">
                <i data-lucide="file-archive" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${v(t.split(/[\\/]/).pop())}</div>
                    <div class="bundle-staged-item-meta bundle-staged-item-meta--external">${v(t)}</div>
                    ${s}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${E(t)}" data-type="external" title="${E(window._t("remove_button"))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `}let o=e.inspectedFolderPath?e.normalizeFolderKey(e.inspectedFolderPath):"";for(let t of e.selectedFolders){let a=e.normalizeFolderKey(t);if(o&&a===o&&e.inspectedFolderPath)continue;let r=o&&a===o?" file-entry-staged-item--active":"",s=e.ba2TotalPaths.get(a),c="";if(s){let f=e.getSelectedCount(a);f<s&&(c=`<div class="staged-partial-badge">${v(window._t("staged_partial_files",f,s))}</div>`)}i+=`
            <div class="file-entry-staged-item file-entry-staged-folder bundle-staged-item bundle-staged-item--folder staged-item${r}" data-path="${E(t)}">
                <i data-lucide="folder" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${v(t.split(/[\\/]/).pop()||t)}</div>
                    <div class="bundle-staged-item-meta">${window._t("staged_folder")}</div>
                    ${c}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${E(t)}" data-type="folder" title="${E(window._t("remove_button"))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `}return i}function on(e){let n=e.getArchiveSelectionKey();if(!n)return"";let i=!!e.inspectorFilter,o=i?e.getFilteredSelectedCount(n):e.getSelectedCount(n),t=i?e.getFilteredEntryCount():e.ba2TotalPaths.get(n)||e.inspectorFileCount||0;return t?i?window._t("inspector_selected_count_filtered",o,t):window._t("inspector_selected_count",o,t):""}function Zi(e){return si(e,{unified:!0})}function Jn(e){let n=e.inspectedFolderPath||(e.inspectedBa2Path?e.inspectedResolvedPath||e.resolveArchivePath(e.inspectedBa2Path):"");return n?`<div class="bundle-path-bar" title="${E(n)}">${v(n)}</div>`:""}function Qn(e){if(e.inspectedFolderPath){let c=E(e.inspectorFilter||""),f=on(e);return`
        <div class="bundle-inspector-pathbar">
            <div class="search-box bundle-inspector-search-wrap">
                <i data-lucide="search"></i>
                <input type="text" id="ba2-inspector-filter" class="bundle-field" placeholder="${v(window._t("inspector_search_placeholder"))}" value="${c}">
                <button type="button" class="search-clear" id="ba2-inspector-filter-clear" title="${E(window._t("clear_search"))}" aria-label="${E(window._t("clear_search"))}" ${e.inspectorFilter?"":"hidden"}>
                    <i data-lucide="x"></i>
                </button>
            </div>
            <div class="bundle-inspector-pathbar-meta">
                <span id="ba2-inspector-count">${v(f)}</span>
            </div>
            <div class="bundle-inspector-pathbar-actions">
                <button type="button" class="bundle-text-btn" id="btn-inspector-select-all">${window._t("inspector_select_all")}</button>
                <button type="button" class="bundle-text-btn" id="btn-inspector-deselect-all">${window._t("inspector_deselect_all")}</button>
            </div>
        </div>
    `}let n=e.getStagedBa2Sources(),i=n.map(c=>`
        <option value="${E(c.inspectPath)}" ${e.normalizeArchiveKey(c.inspectPath)===e.normalizeArchiveKey(e.inspectedBa2Path)?"selected":""}>${v(c.name)}</option>
    `).join(""),o=E(e.inspectorFilter||""),t=e.getArchiveSelectionKey(),a=t&&e.getEffectiveSelectionPaths(t).length>0,r=on(e);return`
        <div class="bundle-inspector-pathbar">
            ${n.length>=2?`
                <select id="bundle-staged-ba2-select" class="bundle-field bundle-staged-ba2-select" title="${E(window._t("staged_items",n.length))}">
                    ${i}
                </select>
            `:""}
            <div class="search-box bundle-inspector-search-wrap">
                <i data-lucide="search"></i>
                <input type="text" id="ba2-inspector-filter" class="bundle-field" placeholder="${v(window._t("inspector_search_placeholder"))}" value="${o}">
                <button type="button" class="search-clear" id="ba2-inspector-filter-clear" title="${E(window._t("clear_search"))}" aria-label="${E(window._t("clear_search"))}" ${e.inspectorFilter?"":"hidden"}>
                    <i data-lucide="x"></i>
                </button>
            </div>
            <div class="bundle-inspector-pathbar-meta">
                ${e.inspectorArchiveType?`<span>${v(e.inspectorArchiveType)}</span>`:""}
                <span id="ba2-inspector-count">${v(r)}</span>
            </div>
            <div class="bundle-inspector-pathbar-actions">
                <button type="button" class="bundle-text-btn" id="btn-inspector-select-all">${window._t("inspector_select_all")}</button>
                <button type="button" class="bundle-text-btn" id="btn-inspector-deselect-all">${window._t("inspector_deselect_all")}</button>
                <button type="button" class="bundle-text-btn" id="btn-inspector-isolate" ${a?"":"disabled"}>${window._t("bundle_add_to_bundle")}</button>
                <button type="button" class="bundle-text-btn" id="btn-inspector-extract" ${a?"":"disabled"}>${window._t("bundle_extract_to_folder")}</button>
            </div>
        </div>
    `}function si(e,{unified:n=!1}={}){let i=!!e.inspectedFolderPath,o=i?e.inspectedFolderPath:e.inspectedBa2Path;if(e.inspectorLoading)return`<div class="ba2-explorer-empty">${v(window._t("inspector_loading"))}</div>`;if(!o)return n?"":`<div class="ba2-explorer-empty">${v(Xi(e))}</div>`;let t=i?"":e.getArchiveSelectionKey(),a=!i&&t?e.getOverlayAdditions(t):[];if((!e.ba2Contents||e.ba2Contents.length===0)&&a.length===0){let y=i?window._t("inspector_folder_empty"):window._t("no_ba2_selected");return`<div class="ba2-explorer-empty">${v(y)}</div>`}let r=e.inspectorFilter||"",s=Array.isArray(e.ba2Contents)?[...e.ba2Contents]:[];if(a.length>0){let y=new Set(s.map(k=>rn(k.path)));for(let{path:k}of a)y.has(k)||(s.push({path:k,unpackedSize:0,added:!0}),y.add(k))}if(r&&(s=s.filter(y=>cn(String(y.path||""),r))),s.length===0)return`<div class="ba2-explorer-empty">${v(window._t("inspector_no_matches"))}</div>`;let c=ln(s),f=dn(c,"",e,1,!1);if(!f)return`<div class="ba2-explorer-empty">${v(window._t("inspector_no_matches"))}</div>`;let l=o.split(/[\\/]/).pop();if(i){let y=e.getArchiveSelectionKey(),k=!!e.inspectorFilter,b=k?e.getFilteredEntryCount():e.ba2TotalPaths.get(y)||s.length,T=k?e.getFilteredSelectedCount(y):e.getSelectedCount(y),m=nn(b,T);return`
            <div class="ba2-file-entry ba2-file-entry--unified ba2-file-entry--folder">
                <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                    <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                        ${m.checked?"checked":""}
                        ${m.indeterminate?'data-indeterminate="true"':""}>
                    <i data-lucide="folder" class="ba2-tree-archive-icon"></i>
                    <span class="ba2-tree-archive-name">${v(l)}</span>
                </div>
                <div class="ba2-tree-children">${f}</div>
            </div>
        `}let p=e.getArchiveSelectionKey(),h=!!e.inspectorFilter,g=h?e.getFilteredEntryCount():e.ba2TotalPaths.get(p)||s.length,u=h?e.getFilteredSelectedCount(p):e.getSelectedCount(p),w=nn(g,u);return n?`
            <div class="ba2-file-entry ba2-file-entry--unified">
                <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                    <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                        ${w.checked?"checked":""}
                        ${w.indeterminate?'data-indeterminate="true"':""}>
                    <i data-lucide="file-archive" class="ba2-tree-archive-icon"></i>
                    <span class="ba2-tree-archive-name">${v(l)}</span>
                </div>
                <div class="ba2-tree-children">${f}</div>
            </div>
        `:`
        <div class="ba2-file-entry">
            <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                    ${w.checked?"checked":""}
                    ${w.indeterminate?'data-indeterminate="true"':""}>
                <i data-lucide="file-archive" class="ba2-tree-archive-icon"></i>
                <span class="ba2-tree-archive-name">${v(l)}</span>
            </div>
            <div class="ba2-tree-children">${f}</div>
        </div>
    `}function ei(e){let n=e.selectedMods.size+e.externalFiles.size+e.selectedFolders.size,i=e.getStagedBa2Sources();if(n===0)return`
            <div class="file-entry-unified file-entry-unified--empty">
                <div class="file-entry-empty">
                    <i data-lucide="package-plus"></i>
                    <div class="file-entry-empty-title">${window._t("workspace_empty")}</div>
                    <div class="file-entry-empty-hint">${window._t("file_entry_drop_hint")}</div>
                </div>
            </div>
        `;let o=!!(e.inspectedBa2Path||e.inspectedFolderPath),t="";o?t=`
            <div class="ba2-inspector-split">
                <div class="ba2-explorer-tree">${si(e,{unified:!0})}</div>
                ${li(e)}
            </div>
            <div id="ba2-audio-dock-slot">${di(e)}</div>
        `:i.length>0?t=`
            <div class="file-entry-hint">${v(window._t("file_entry_expand_ba2"))}</div>
        `:e.selectedFolders.size>0?t=`
            <div class="file-entry-hint">${v(window._t("file_entry_expand_folder"))}</div>
        `:t=`
            <div class="file-entry-hint">${v(window._t("file_entry_folders_only"))}</div>
        `;let a=ji(e);return`
        <div class="file-entry-unified">
            ${a?`<div class="file-entry-staged-roots">${a}</div>`:""}
            <div class="file-entry-inspect">${t}</div>
        </div>
    `}function Ze(e){let n=String(e||"").split("/");return n[n.length-1]||e}var ri=new Set(["mp3","wav","ogg","flac","xwm","fuz"]);function Ji(e){let n=String(e||"").split(".").pop().toLowerCase();return ri.has(n)?"file-audio":"file"}function ft(e){let n=Math.max(0,Math.floor(Number(e)||0)),i=Math.floor(n/60),o=n%60;return`${i}:${String(o).padStart(2,"0")}`}function an(e){return e?e>=1e3?`${(e/1e3).toFixed(e%1e3===0?0:1)} kHz`:`${e} Hz`:""}function li(e){let n=!!(e.inspectedBa2Path&&e.previewPath),i=e.previewResult?.kind==="audio",o=e.previewResult?.kind==="swf",t=o?window._t("preview_extract_swf"):window._t("preview_extract_file"),a=o?window._t("preview_extract_swf_hint"):window._t("preview_extract_file"),r=n&&!i?`<button type="button" class="bundle-text-btn ba2-preview-extract" id="btn-preview-extract" title="${E(a)}">${v(t)}</button>`:"",s;if(!e.previewPath)s=`<div class="ba2-preview-empty">${v(window._t("preview_hint"))}</div>`;else if(e.previewLoading)s=`
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${v(Ze(e.previewPath))}</div>
            </div>
            <div class="ba2-preview-empty">${v(window._t("preview_loading"))}</div>
        `;else if(e.previewResult?.kind==="image"&&e.previewResult.dataUrl){let h=e.previewResult,g=[];h.width&&h.height&&g.push(`${h.width}\xD7${h.height}`),h.format&&g.push(h.format),h.mips&&g.push(window._t("preview_mips",h.mips)),h.size&&g.push(we(h.size));let u=h.width&&h.height&&Math.max(h.width,h.height)<=256;s=`
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${v(Ze(e.previewPath))}</div>
                <div class="ba2-preview-meta">${v(g.join(" \xB7 "))}</div>
            </div>
            <div class="ba2-preview-stage${u?" ba2-preview-stage--small":""}"><img alt="" src="${E(h.dataUrl)}"></div>
        `}else if(e.previewResult?.kind==="audio")s=Qi(e,e.previewResult);else if(e.previewResult?.kind==="material")s=to(e,e.previewResult);else if(e.previewResult?.kind==="hex")s=no(e,e.previewResult);else if(e.previewResult?.kind==="swf")s=ui(e,e.previewResult);else if(e.previewResult?.kind==="mesh")s=fi(e,e.previewResult);else if(e.previewResult?.kind==="text"){let h=e.previewResult;s=Mt({idPrefix:"ba2-text-font",name:Ze(e.previewPath),meta:we(h.size),text:h.text,truncated:h.truncated,showPopout:!0})}else{let h=e.previewResult,g=[];h?.format&&g.push(h.format),h?.width&&h?.height&&g.push(`${h.width}\xD7${h.height}`),h?.size&&g.push(we(h.size));let u=ii(h?.error);s=`
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${v(Ze(e.previewPath))}</div>
                ${g.length?`<div class="ba2-preview-meta">${v(g.join(" \xB7 "))}</div>`:""}
            </div>
            <div class="ba2-preview-empty">${v(u)}</div>
        `}let c=i||e.previewLoading&&ci(e.previewPath),f=!e.previewPath||c&&!e._audioInfoOpen?" ba2-preview-pane--hidden":"",p=!e.previewLoading&&["mesh","image","swf"].includes(e.previewResult?.kind)?`<button type="button" class="bundle-text-btn ba2-preview-popout" data-preview-popout>${v(window._t("bundle_preview_popout"))}</button>`:"";return`
        <aside class="ba2-preview-pane${f}">
            ${s}
            ${p||r?`<div class="ba2-preview-footer">${p}${r}</div>`:""}
        </aside>
    `}function Qi(e,n){let i=n.audio||{},o=[];i.codec&&o.push(i.codec),i.sampleRate&&o.push(an(i.sampleRate)),i.channels===1?o.push(window._t("preview_audio_mono")):i.channels===2?o.push(window._t("preview_audio_stereo")):i.channels&&o.push(window._t("preview_audio_channels",i.channels)),i.duration&&o.push(ft(i.duration)),n.size&&o.push(we(n.size));let t=[];i.codec&&t.push([window._t("preview_audio_codec"),i.codec]),i.sampleRate&&t.push([window._t("preview_audio_sample_rate"),an(i.sampleRate)]),i.channels&&t.push([window._t("preview_audio_channels_label"),i.channels===1?window._t("preview_audio_mono"):i.channels===2?window._t("preview_audio_stereo"):String(i.channels)]),i.duration&&t.push([window._t("preview_audio_duration"),ft(i.duration)]),n.size&&t.push([window._t("preview_audio_size"),we(n.size)]);let a=t.map(([s,c])=>`
            <div class="ba2-audio-row">
                <span class="ba2-audio-label">${v(s)}</span>
                <span class="ba2-audio-value">${v(String(c))}</span>
            </div>`).join(""),r=i.lipBytes?`<div class="ba2-preview-note">${v(window._t("preview_audio_lip",we(i.lipBytes)))}</div>`:"";return`
        ${Je(e,o.join(" \xB7 "))}
        ${a?`<div class="ba2-audio-info">${a}</div>`:""}
        ${r}
        <div class="ba2-preview-audio-hint">${v(window._t("preview_audio_space_hint"))}</div>
    `}function ci(e){let n=String(e||"").split(".").pop().toLowerCase();return ri.has(n)}function eo(e,n){let i=[],o=String(e.previewPath||"").split("/").filter(Boolean);return o.length>1&&i.push(o[o.length-2]),n.codec&&i.push(n.codec),n.sampleRate&&i.push(an(n.sampleRate)),n.channels===1?i.push(window._t("preview_audio_mono")):n.channels===2?i.push(window._t("preview_audio_stereo")):n.channels&&i.push(window._t("preview_audio_channels",n.channels)),n.silent&&i.push(window._t("preview_audio_silent_label")),i.join(" \u2022 ")}function di(e){let n=e.previewResult?.kind==="audio",i=!n&&e.previewLoading&&ci(e.previewPath);if(!n&&!i)return"";let o=n?e.previewResult:{},t=o.audio||{},a=o.audioUrl?`https://f76manager.app/${o.audioUrl}`:"",r=t.duration?ft(t.duration):"0:00",s=Math.round((e._audioVolume??1)*100),c=window._t("preview_audio_play"),f=i?window._t("preview_loading"):eo(e,t),l=i?"disabled":"";return`
        <div class="ba2-audio-dock${i?" ba2-audio-dock--loading":""}">
            ${n?`<audio preload="metadata" class="ba2-preview-audio-hidden" id="ba2-preview-audio"
                data-audio-url="${E(a)}"></audio>`:""}
            <input type="range" class="ba2-audio-slider ba2-audio-seek" id="ba2-audio-seek"
                min="0" max="10000" value="0" step="1" style="--value: 0%" ${l}
                title="${E(window._t("preview_audio_seek"))}" aria-label="${E(window._t("preview_audio_seek"))}">
            <div class="ba2-audio-player" id="ba2-audio-player">
                <div class="ba2-audio-dock-info">
                    <div class="ba2-audio-dock-art"><i data-lucide="audio-lines"></i></div>
                    <div class="ba2-audio-dock-text">
                        <div class="ba2-audio-dock-name" title="${E(e.previewPath||"")}">${v(Ze(e.previewPath))}</div>
                        <div class="ba2-audio-dock-sub">${v(f)}</div>
                    </div>
                </div>
                <div class="ba2-audio-dock-controls">
                    <button type="button" class="ba2-audio-icon-btn" id="ba2-audio-prev"
                        title="${E(window._t("preview_audio_prev"))}" aria-label="${E(window._t("preview_audio_prev"))}">
                        <i data-lucide="skip-back"></i>
                    </button>
                    <button type="button" class="ba2-audio-play" id="ba2-audio-play" ${l}
                        title="${E(window._t("preview_shortcut_space",c))}" aria-label="${E(c)}">
                        <span id="ba2-audio-icon-play"><i data-lucide="play"></i></span>
                        <span id="ba2-audio-icon-pause" hidden><i data-lucide="pause"></i></span>
                    </button>
                    <button type="button" class="ba2-audio-icon-btn" id="ba2-audio-next"
                        title="${E(window._t("preview_audio_next"))}" aria-label="${E(window._t("preview_audio_next"))}">
                        <i data-lucide="skip-forward"></i>
                    </button>
                </div>
                <div class="ba2-audio-dock-right">
                    ${e.inspectedBa2Path?`<button type="button" class="ba2-audio-extract" id="ba2-audio-extract" ${l}
                        title="${E(window._t("preview_extract_file"))}" aria-label="${E(window._t("preview_extract_file"))}">
                        <i data-lucide="download"></i><span class="ba2-audio-extract-label">${v(window._t("preview_extract_file"))}</span>
                    </button>`:""}
                    <span class="ba2-audio-time" id="ba2-audio-time">0:00 / ${v(r)}</span>
                    <button type="button" class="ba2-audio-icon-btn" id="ba2-audio-loop" ${l}
                        title="${E(window._t("preview_audio_loop"))}" aria-label="${E(window._t("preview_audio_loop"))}" aria-pressed="false">
                        <i data-lucide="repeat"></i>
                    </button>
                    <button type="button" class="ba2-audio-icon-btn${e._audioInfoOpen?" ba2-audio-icon-btn--on":""}" id="ba2-audio-info"
                        title="${E(window._t("preview_audio_info"))}" aria-label="${E(window._t("preview_audio_info"))}" aria-pressed="${e._audioInfoOpen?"true":"false"}">
                        <i data-lucide="info"></i>
                    </button>
                    <div class="ba2-audio-volume-group">
                        <button type="button" class="ba2-audio-icon-btn" id="ba2-audio-mute"
                            title="${E(window._t("preview_audio_mute"))}" aria-label="${E(window._t("preview_audio_mute"))}">
                            <span id="ba2-audio-icon-volume"><i data-lucide="volume-2"></i></span>
                            <span id="ba2-audio-icon-muted" hidden><i data-lucide="volume-x"></i></span>
                        </button>
                        <input type="range" class="ba2-audio-slider ba2-audio-volume" id="ba2-audio-volume"
                            min="0" max="100" value="${s}" step="1" style="--value: ${s}%"
                            title="${E(window._t("preview_audio_volume"))}" aria-label="${E(window._t("preview_audio_volume"))}">
                    </div>
                </div>
            </div>
        </div>
    `}function Je(e,n){return`
        <div class="ba2-preview-header">
            <div class="ba2-preview-name">${v(Ze(e.previewPath))}</div>
            ${n?`<div class="ba2-preview-meta">${v(n)}</div>`:""}
        </div>
    `}function ti(e){let n=`preview_role_${e||"texture"}`,i=window._t(n);return i===n?window._t("preview_role_texture"):i}function to(e,n){let i=n.material||{},o=Array.isArray(i.textures)?i.textures:[],t=e.previewMaterialZoom;if(t!=null&&o[t]?.dataUrl){let c=o[t];return`
            ${Je(e,ti(c.role))}
            <button type="button" class="bundle-text-btn" id="btn-preview-material-back">${v(window._t("preview_material_back"))}</button>
            <div class="ba2-preview-stage"><img alt="" src="${E(c.dataUrl)}"></div>
            <div class="ba2-preview-note">${v(c.path||"")}</div>
        `}let a=[i.signature,i.version?`v${i.version}`:""].filter(Boolean).join(" "),r=o.map((c,f)=>{let l=c.dataUrl?`<button type="button" class="ba2-material-thumb" data-material-texture="${f}"><img alt="" src="${E(c.dataUrl)}"></button>`:`<div class="ba2-material-thumb ba2-material-thumb--missing">${v(window._t("preview_texture_missing"))}</div>`,p=c.found?c.archive||"":window._t("preview_texture_missing");return`
            <div class="ba2-material-row">
                ${l}
                <div class="ba2-material-copy">
                    <div class="ba2-material-role">${v(ti(c.role))}</div>
                    <div class="ba2-material-path" title="${E(c.path||"")}">${v(c.path||"")}</div>
                    <div class="ba2-material-where">${v(p)}</div>
                </div>
            </div>
        `}).join(""),s=i.template?`<div class="ba2-preview-note">${v(i.template)}</div>`:"";return`
        ${Je(e,a)}
        ${s}
        <div class="ba2-material-list">${r||`<div class="ba2-preview-empty">${v(window._t("preview_unavailable"))}</div>`}</div>
    `}function no(e,n){let i=Math.min(n.size||0,4096),o=n.error==="mesh_too_large"?window._t("preview_mesh_too_large"):n.error==="audio_decode_failed"?window._t("preview_audio_decode_failed"):n.error==="audio_codec_unsupported"?window._t("preview_audio_codec_unsupported"):n.error==="hkx_unsupported"?window._t("preview_hkx_unsupported"):n.error==="not_swf"||n.error==="swf_parse"||n.error==="swf_decompress"?window._t("preview_swf_failed"):window._t("preview_hex_note",we(i),we(n.size));return`
        ${Je(e,we(n.size))}
        <div class="ba2-preview-note">${v(o)}</div>
        <pre class="ba2-preview-text ba2-preview-hex">${v(io(n.hex))}</pre>
    `}function ui(e,n){let i=n.swf||{},o=e.previewSwfTab||"pictures",t=Array.isArray(i.images)?i.images:[],a=Array.isArray(i.scripts)?i.scripts:[],r=Array.isArray(i.texts)?i.texts:[],s=Array.isArray(i.symbols)?i.symbols:[],c=[];i.version&&c.push(`SWF ${i.version}`),i.stageWidth&&i.stageHeight&&c.push(`${i.stageWidth}\xD7${i.stageHeight}`),i.frameCount&&c.push(window._t("preview_swf_frames",i.frameCount)),n.size&&c.push(we(n.size));let f=(h,g)=>`<button type="button" class="bundle-text-btn ba2-swf-tab${o===h?" ba2-swf-tab--on":""}" data-swf-tab="${h}">${v(g)}</button>`,l=`
        <div class="ba2-swf-tabs">
            ${f("pictures",window._t("preview_swf_pictures"))}
            ${f("code",window._t("preview_swf_code"))}
            ${f("text",window._t("preview_swf_text"))}
        </div>
    `,p="";if(o==="code"){let h=Math.min(Math.max(0,Number(e.previewSwfScriptIndex)||0),Math.max(0,a.length-1)),g=a.map((y,k)=>`<option value="${k}"${k===h?" selected":""}>${v(y.name||window._t("preview_swf_script",k+1))}</option>`).join(""),u=a[h]?.text||window._t("preview_swf_no_code"),w=i.truncated?`<div class="ba2-preview-note">${v(window._t("preview_swf_truncated"))}</div>`:"";p=`
            ${a.length>1?`<select class="ba2-swf-script-select" id="ba2-swf-script-select">${g}</select>`:""}
            ${w}
            <pre class="ba2-preview-text ba2-swf-code">${v(u)}</pre>
        `}else if(o==="text"){let h=r.map(u=>`<li>${v(u)}</li>`).join(""),g=s.map(u=>`<li>${v(u)}</li>`).join("");p=`
            <div class="ba2-swf-text-block">
                <div class="ba2-swf-text-title">${v(window._t("preview_swf_strings"))}</div>
                ${h?`<ul class="ba2-swf-text-list">${h}</ul>`:`<div class="ba2-preview-empty">${v(window._t("preview_swf_no_text"))}</div>`}
            </div>
            <div class="ba2-swf-text-block">
                <div class="ba2-swf-text-title">${v(window._t("preview_swf_symbols"))}</div>
                ${g?`<ul class="ba2-swf-text-list">${g}</ul>`:`<div class="ba2-preview-empty">${v(window._t("preview_swf_no_symbols"))}</div>`}
            </div>
        `}else{let h=e.previewSwfImageZoom,g=Array.isArray(i.stageFrames)&&i.stageFrames.length?i.stageFrames:i.stageDataUrl?[i.stageDataUrl]:[];if(h==="stage"&&g[0]){let u=Math.max(1,Number(i.fps)||12),y=g.length>1?pi({duration:g.length/u}):"";p=`
                <button type="button" class="bundle-text-btn" id="btn-preview-swf-back">${v(window._t("preview_material_back"))}</button>
                <div class="ba2-preview-stage ba2-swf-checker"><img id="ba2-swf-stage-img" alt="" src="${E(g[0])}"></div>
                ${y}
                <div class="ba2-preview-note">${v(window._t("preview_swf_stage"))}</div>
            `}else if(h!=null&&t[h]?.dataUrl){let u=t[h],w=[u.name,u.width&&u.height?`${u.width}\xD7${u.height}`:"",u.format].filter(Boolean).join(" \xB7 ");p=`
                <button type="button" class="bundle-text-btn" id="btn-preview-swf-back">${v(window._t("preview_material_back"))}</button>
                <div class="ba2-preview-stage ba2-swf-checker"><img alt="" src="${E(u.dataUrl)}"></div>
                <div class="ba2-preview-note">${v(w)}</div>
            `}else{let u=i.stageDataUrl?`<div class="ba2-material-row">
                    <button type="button" class="ba2-material-thumb ba2-swf-checker" data-swf-image="stage"><img alt="" src="${E(i.stageDataUrl)}"></button>
                    <div class="ba2-material-copy">
                        <div class="ba2-material-role">${v(window._t("preview_swf_stage"))}</div>
                        <div class="ba2-material-path">${v(`${i.stageWidth||0}\xD7${i.stageHeight||0}`)}</div>
                    </div>
                </div>`:"",w=t.map((y,k)=>{let b=y.dataUrl?`<button type="button" class="ba2-material-thumb ba2-swf-checker" data-swf-image="${k}"><img alt="" src="${E(y.dataUrl)}"></button>`:`<div class="ba2-material-thumb ba2-material-thumb--missing">${v(window._t("preview_unavailable"))}</div>`,T=y.width&&y.height?`${y.width}\xD7${y.height}`:"";return`
                    <div class="ba2-material-row">
                        ${b}
                        <div class="ba2-material-copy">
                            <div class="ba2-material-role">${v(y.name||window._t("preview_swf_bitmap",y.id??k))}</div>
                            <div class="ba2-material-path">${v([T,y.format].filter(Boolean).join(" \xB7 "))}</div>
                        </div>
                    </div>
                `}).join("");p=`
                <div class="ba2-material-list">
                    ${u}${w||(i.stageDataUrl?"":`<div class="ba2-preview-empty">${v(window._t("preview_swf_no_pictures"))}</div>`)}
                </div>
            `}}return`
        ${Je(e,c.join(" \xB7 "))}
        ${l}
        ${p}
    `}function io(e){let n="";try{n=atob(e||"")}catch{return""}let i=[];for(let o=0;o<n.length;o+=16){let t=[],a="";for(let r=0;r<16;r++)if(o+r<n.length){let s=n.charCodeAt(o+r);t.push(s.toString(16).padStart(2,"0")),a+=s>=32&&s<127?n[o+r]:"."}else t.push("  ");i.push(`${o.toString(16).padStart(8,"0")}  ${t.join(" ")}  ${a}`)}return i.join(`
`)}function oo(e){let n=e.textureStatus||"ok";if(n==="ok")return"";let i=e.texturePath||e.material||"";return n==="material_not_found"?window._t("preview_tex_material_not_found",i):n==="no_diffuse"?window._t("preview_tex_no_diffuse",i):n==="texture_not_found"?window._t("preview_tex_not_found",i):n==="decode_failed"?window._t("preview_tex_decode_failed",i,e.textureFormat||""):window._t("preview_tex_no_material")}function fi(e,n){let i=n.mesh||{},o=Array.isArray(i.shapes)?i.shapes:[],t=i.bones&&Array.isArray(i.bones.names)?i.bones.names.length:0,a=i.animation||null,r=a&&Number(a.frameCount)>1&&Number(a.duration)>0,s=!!a&&t>0,c=s?!!e._meshModelVisible&&o.length>0:o.length>0,f=c?o:[],l=t>0&&f.length===0,p=[...new Set(f.map($=>$.material).filter(Boolean))],h=l?r?window._t("preview_animation",t,ft(a.duration)):window._t("preview_skeleton",t):window._t("preview_mesh_stats",f.length,i.vertexCount||0,i.triangleCount||0),g=i.skipped?`<div class="ba2-preview-note">${v(window._t("preview_shapes_skipped",i.skipped))}</div>`:"",u=r&&a.trimmed?`<div class="ba2-preview-note">${v(window._t("preview_hkx_trimmed"))}</div>`:"",w=i.modelStatus||"",y=w==="not_found"?`<div class="ba2-preview-note">${v(window._t("preview_hkx_model_not_found"))}</div>`:w==="no_match"?`<div class="ba2-preview-note">${v(window._t("preview_hkx_model_no_match"))}</div>`:c&&i.modelPath?`<div class="ba2-preview-note" title="${E(i.modelPath)}">${v(i.modelPath.split("/").pop())}</div>`:"",k=p.length?`<div class="ba2-preview-note" title="${E(p.join(`
`))}">${v(p[0])}${p.length>1?` +${p.length-1}`:""}</div>`:"",b=f.map($=>oo($)).filter(Boolean),T=b.length?`<ul class="ba2-preview-reasons">${b.map($=>`<li>${v($)}</li>`).join("")}</ul>`:"",m=l?"":`<button type="button" class="bundle-text-btn" id="btn-mesh-wire">${v(window._t("preview_wireframe"))}</button>`,x=!!e._meshModelLoading,I=s?`<button type="button" class="bundle-text-btn${c?" ba2-preview-mesh-tool--on":""}" id="btn-mesh-model" ${x?"disabled":""}>${v(x?window._t("preview_hkx_model_loading"):c?window._t("preview_hkx_hide_model"):window._t("preview_hkx_show_model"))}</button>`:"",A=r?pi(a):"";return`
        ${Je(e,h)}
        ${k}
        ${y}
        ${T}
        ${g}
        ${u}
        <div class="ba2-preview-stage ba2-preview-stage--mesh" id="ba2-mesh-stage"></div>
        ${A}
        <div class="ba2-preview-mesh-tools">
            ${I}
            ${m}
            <button type="button" class="bundle-text-btn" id="btn-mesh-reset">${v(window._t("preview_reset_view"))}</button>
            <span class="ba2-preview-mesh-hint">${v(window._t("preview_mesh_controls"))}</span>
        </div>
    `}function pi(e){let n=Number(e.duration)||0,i=ft(n),o=window._t("preview_audio_play");return`
        <div class="ba2-mesh-anim" id="ba2-mesh-anim">
            <button type="button" class="ba2-audio-play" id="ba2-mesh-anim-play"
                title="${E(window._t("preview_shortcut_space",o))}" aria-label="${E(o)}">
                <span id="ba2-mesh-anim-icon-play" hidden><i data-lucide="play"></i></span>
                <span id="ba2-mesh-anim-icon-pause"><i data-lucide="pause"></i></span>
            </button>
            <input type="range" class="ba2-audio-slider ba2-mesh-anim-seek" id="ba2-mesh-anim-seek"
                min="0" max="1000" value="0" step="1" style="--value: 0%"
                aria-label="${E(window._t("preview_audio_play"))}">
            <span class="ba2-audio-time" id="ba2-mesh-anim-time">0:00 / ${v(i)}</span>
            <button type="button" class="ba2-audio-icon-btn ba2-audio-icon-btn--on" id="ba2-mesh-anim-loop"
                title="${E(window._t("preview_audio_loop"))}" aria-label="${E(window._t("preview_audio_loop"))}" aria-pressed="true">
                <i data-lucide="repeat"></i>
            </button>
        </div>
    `}function mi(e){let n=e.inspectorFilter||"",i=e.ba2Contents||[];return n&&(i=i.filter(o=>cn(String(o.path||""),n))),i}function ao(e,n){if(!n)return e;let i=n.split("/").filter(Boolean),o=e;for(let t of i){if(!o.folders[t])return null;o=o.folders[t]}return o}function so(e,{foldersWithSubfoldersOnly:n=!1}={}){let i=mi(e);if(!i.length)return[];let o=ln(i),t=[],a=(r,s)=>{for(let c of Object.keys(r.folders).sort((f,l)=>f.localeCompare(l))){let f=r.folders[c],l=s?`${s}/${c}`:c,p=Object.keys(f.folders).length>0;(!n||p)&&t.push(l),a(f,l)}};return a(o,""),t}function ro(e,n){let i=mi(e);if(!i.length)return"";let o=ln(i),t=ao(o,n);if(!t)return"";let a=n.split("/").filter(Boolean).length+1;return dn(t,n,e,a,!1)}function sn(e){return String(e?.name||e?.originalName||"").replace(/^Bundles\//i,"").replace(/\.ba2$/i,"")}function ni(e,n){let i={sensitivity:"base",numeric:!0},o=sn(e).localeCompare(sn(n),void 0,i);return o!==0?o:String(e?.originalName||"").localeCompare(String(n?.originalName||""),void 0,i)}function lo(e,n){let i=[...n];if(e.bundlesSortField==="index"){let t=new Map;return(Array.isArray(e.bundlesCustomOrder)?e.bundlesCustomOrder:[]).forEach((a,r)=>{let s=String(a||"");s&&!t.has(s)&&t.set(s,r)}),i.sort((a,r)=>{let s=t.get(String(a?.originalName||""))??Number.POSITIVE_INFINITY,c=t.get(String(r?.originalName||""))??Number.POSITIVE_INFINITY;return s!==c?s-c:ni(a,r)})}let o=e.bundlesSortOrder==="desc"?-1:1;return i.sort((t,a)=>o*ni(t,a))}var Qe={renderInspectorContent:ei,renderInspectorToolbar:Qn,renderInspectorPathFooter:Jn,renderMeshPreview:fi,renderSwfPreview:ui,formatBa2Size:we,previewNoneMessage:ii,renderExplorerTreeHtml:Zi,getInspectorCountLabel:on,renderFolderChildrenHtml:ro,collectFolderPaths:so,renderPreviewPaneHtml:li,renderAudioDockHtml:di,render(e,n){if(e.isCreating)return this.renderWizard(e,n);let i=lo(e,(n?.mods??[]).filter(a=>a.isBundle));if(i.length===0)return`
                <div class="bundle-page animate-fade" style="padding: 24px; display: flex; flex-direction: column; gap: 24px; height: 100%;">
                    <div class="mods-toolbar" style="background: var(--bg-surface); border: 1px solid var(--border-color); padding: 16px 24px; border-radius: 12px; display: flex; justify-content: space-between; align-items: center;">
                        <div class="toolbar-left" style="display: flex; align-items: center; gap: 16px;">
                            <div class="header-with-icon" style="display: flex; align-items: center; gap: 12px;">
                                <i data-lucide="archive" style="width: 24px; height: 24px; color: var(--primary-green);"></i>
                                <h2 style="margin: 0; font-size: 1.25rem; font-weight: 700;">${window._t("bundle_creations")}</h2>
                            </div>
                        </div>
                        <div class="tool-buttons">
                            <button class="btn-secondary" id="btn-show-wizard">
                                <i data-lucide="plus"></i> ${window._t("create_new_bundle")}
                            </button>
                        </div>
                    </div>

                    <div class="empty-state-container polished" style="flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; background: rgba(255, 255, 255, 0.02); border: 1px dashed rgba(255, 255, 255, 0.1); border-radius: 16px; text-align: center; padding: 48px;">
                        <div class="empty-state-icon" style="width: 80px; height: 80px; background: rgba(var(--primary-rgb), 0.12); border-radius: 50%; display: flex; align-items: center; justify-content: center; margin-bottom: 24px;">
                            <i data-lucide="layers" style="width: 40px; height: 40px; color: var(--primary-green);"></i>
                        </div>
                        <h3>${window._t("no_bundles_found")}</h3>
                        <p style="color: var(--text-muted); max-width: 400px; line-height: 1.6; margin-bottom: 32px;">${window._t("no_bundles_desc")}</p>
                        <button class="btn primary" id="btn-create-bundle" style="padding: 12px 24px; font-size: 1rem;">
                            <i data-lucide="plus"></i> ${window._t("create_first_bundle")}
                        </button>
                    </div>
                </div>`;let o=window._t("search_creations_placeholder")||window._t("search_mods_placeholder")||"Search creations\u2026",t=String(e.lastSearchTerm||"");return`
            <div class="bundle-page mods-page animate-fade" onclick="document.querySelectorAll('.bundle-menu-dropdown').forEach(e => e.remove())">
                <div class="mods-toolbar">
                    <div class="toolbar-left">
                        <div class="search-box">
                            <i data-lucide="search"></i>
                            <input type="text" id="bundles-search" placeholder="${E(o)}" value="${E(t)}">
                            <button type="button" class="search-clear" id="bundles-search-clear" title="${E(window._t("clear_search"))}" aria-label="${E(window._t("clear_search"))}">
                                <i data-lucide="x"></i>
                            </button>
                        </div>
                    </div>
                    <div class="tool-buttons mods-toolbar-actions">
                        <button type="button" class="btn-secondary btn-deploy-primary" id="btn-show-wizard">
                            <i data-lucide="plus"></i>
                            <span>${window._t("create_new_bundle")}</span>
                        </button>
                    </div>
                </div>

                <div class="mods-list-container">
                    <div class="mods-table-container">
                        <table class="mods-table">
                            <colgroup>
                                <col class="col-drag-handle">
                                <col class="col-checkbox">
                                <col class="col-mod-name">
                                <col class="col-type">
                                <col class="col-version">
                                <col class="col-actions">
                            </colgroup>
                            <thead>
                                <tr>
                                    <th style="width: 44px"></th>
                                    <th style="width: 40px"></th>
                                    <th class="sortable" data-sort="name">${window._t("name")} ${this.renderBundlesSortIcon(e,"name")}</th>
                                    <th class="type-col-header">${window._t("type")}</th>
                                    <th class="version-col-header">${window._t("version")}</th>
                                    <th class="actions-col">${window._t("actions")}</th>
                                </tr>
                            </thead>
                            <tbody id="bundles-list-body">
                                ${i.map(a=>this.renderBundleRow(a)).join("")}
                                <tr class="bundle-no-match-row" id="bundles-no-match" hidden>
                                    <td colspan="6" style="text-align: center; color: var(--text-muted); padding: 24px;">
                                        ${v(window._t("bundles_no_matches")||"No creations match your search.")}
                                    </td>
                                </tr>
                            </tbody>
                        </table>
                    </div>
                </div>
            </div>
        `},renderBundleRow(e){let n=e.status==="enabled",i=e.originalName||"",o=sn(e),t=String(i||"").replace(/^Bundles\//i,""),a=n?window._t("in_mod_list"):window._t("storage_only"),r=e.version&&String(e.version).trim()?String(e.version).trim():"-",s=(o+" "+i+" "+t+" "+a+" "+r).toLowerCase(),c=E(i),f=E(e.status||""),l=Jt(i),p=Jt(e.status||"disabled");return`
            <tr class="mod-row bundle-row ${n?"":"mod-disabled"}" data-name="${c}" data-status="${f}" data-search-text="${E(s)}" draggable="false">
                <td class="drag-handle-cell">
                    <div class="drag-handle-wrapper" draggable="true" data-name="${c}">
                        <i data-lucide="grip-vertical"></i>
                    </div>
                </td>
                <td class="checkbox-cell" onclick="event.stopPropagation();">
                    <input type="checkbox" class="mod-select" ${n?"checked":""} onclick="window.handleToggleBundle('${l}', '${p}'); event.stopPropagation();">
                </td>
                <td class="mod-name-cell">
                    <div class="mod-name-wrapper">
                        <span class="mod-name" title="${E(o)}">${v(o)}</span>
                        <span class="mod-sep" style="display:none">/</span>
                        <span class="mod-filename" title="${E(i)}" style="display:none">${v(t)}</span>
                    </div>
                </td>
                <td class="type-cell">
                    <span class="badge badge-ba2">BA2</span>
                </td>
                <td class="version-cell" title="${E(r)}">
                    <span class="mod-version-text">${v(r)}</span>
                </td>
                <td class="actions-cell">
                    <div class="actions-cell-inner">
                        <span class="action-slot action-slot-update"></span>
                        <span class="action-slot action-slot-unverified">
                            <button type="button" class="btn-icon bundle-menu-trigger" title="${E(window._t("actions"))}" data-name="${c}" data-status="${f}" onclick="window.nuclearOpenBundleMenu(this); event.stopPropagation();" onpointerdown="event.stopPropagation();" onmousedown="event.stopPropagation();">
                                <i data-lucide="more-vertical"></i>
                            </button>
                        </span>
                        <span class="action-slot action-slot-edit">
                            <button type="button" class="btn-icon btn-edit-mod" title="${E(window._t("edit_bundle")||"Edit")}" data-name="${c}" onclick="window.handleEditBundle('${l}'); event.stopPropagation();" onpointerdown="event.stopPropagation();" onmousedown="event.stopPropagation();">
                                <i data-lucide="edit-3"></i>
                            </button>
                        </span>
                        <span class="action-slot action-slot-delete">
                            <button type="button" class="btn-icon btn-delete-mod" title="${E(window._t("delete_file")||"Delete")}" data-name="${c}" onclick="window.handleDeleteBundleWithConfirm && window.handleDeleteBundleWithConfirm('${l}'); event.stopPropagation();" onpointerdown="event.stopPropagation();" onmousedown="event.stopPropagation();" style="position: relative; z-index: 50; color: var(--danger-red);">
                                <i data-lucide="trash-2"></i>
                            </button>
                        </span>
                    </div>
                </td>
            </tr>
        `},renderBundlesSortIcon(e,n){return e.bundlesSortField!==n?'<i data-lucide="chevrons-up-down" class="sort-icon-muted"></i>':e.bundlesSortOrder==="desc"?'<i data-lucide="chevron-down" class="sort-icon-active"></i>':'<i data-lucide="chevron-up" class="sort-icon-active"></i>'},renderWizard(e,n){let i=Array.from(e.selectedMods),o=Array.from(e.externalFiles),t=Array.from(e.selectedFolders||[]),a=i.length+o.length+t.length;if(e.isPickingInternal)return this.renderInternalPicker(e,n);let r=window._t("bundle_format_auto"),s=e.editingBundle,c=e.canCreateBundle(),f=e.canUseArchiveSelection(),l=e.canExtractSelection(),p=E(window._t("create_ba2_info_label")),h=v(window._t("create_ba2_info"));return`
            <div class="bundle-wizard workspace-view">
                <div class="bundle-wizard-toolbar-wrap">
                    <div class="mods-toolbar bundle-wizard-toolbar bundle-wizard-toolbar-main">
                        <div class="toolbar-left bundle-wizard-nav">
                            <button class="btn-icon" id="btn-cancel-wizard" title="${window._t("back")}">
                                <i data-lucide="arrow-left"></i>
                            </button>
                            <div class="header-with-icon">
                                <h2 class="bundle-wizard-title">${s?v(window._t("editing_bundle_title",s.name)):window._t("bundling_workspace")}</h2>
                            </div>
                        </div>
                        <div class="tool-buttons mods-toolbar-actions">
                            <button type="button" class="btn-secondary btn-deploy-primary btn-start-bundling" ${c?"":"disabled"}>
                                <i data-lucide="${s?"save":"zap"}"></i>
                                <span>${window._t(s?"save_bundle":"create_bundle")}</span>
                            </button>
                            <div class="bundle-create-info-wrap">
                                <button type="button" class="btn-secondary bundle-create-info-btn" id="btn-create-ba2-info" aria-expanded="false" aria-controls="create-ba2-info-popover" aria-describedby="create-ba2-info-popover" aria-label="${p}">
                                    <i data-lucide="info"></i>
                                </button>
                                <div class="bundle-create-info-popover" id="create-ba2-info-popover" role="tooltip" hidden>${h}</div>
                            </div>
                            <div class="mods-actions-menu-wrap">
                                <button type="button" class="btn-secondary mods-actions-trigger" id="btn-bundle-actions" aria-haspopup="true" aria-expanded="false" title="${window._t("actions")}">
                                    <i data-lucide="more-horizontal"></i>
                                </button>
                                <div class="mods-actions-dropdown" id="bundle-actions-dropdown" hidden>
                                    <button type="button" class="mods-actions-item" id="btn-add-external">
                                        <i data-lucide="plus"></i>
                                        <span>${window._t("add_external_ba2")}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-add-internal">
                                        <i data-lucide="list-plus"></i>
                                        <span>${window._t("add_mod_from_list")}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-add-folder">
                                        <i data-lucide="folder-plus"></i>
                                        <span>${window._t("add_folder")}</span>
                                    </button>
                                    <div class="mods-actions-divider" role="separator"></div>
                                    <button type="button" class="mods-actions-item" id="btn-menu-select-all" ${f?"":"disabled"}>
                                        <i data-lucide="list-checks"></i>
                                        <span>${window._t("inspector_select_all")}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-deselect-all" ${f?"":"disabled"}>
                                        <i data-lucide="list-minus"></i>
                                        <span>${window._t("inspector_deselect_all")}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-isolate" ${l?"":"disabled"}>
                                        <i data-lucide="package-plus"></i>
                                        <span>${window._t("bundle_add_to_bundle")}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-extract" ${l?"":"disabled"}>
                                        <i data-lucide="folder-open"></i>
                                        <span>${window._t("bundle_extract_to_folder")}</span>
                                    </button>
                                    <div class="mods-actions-divider" role="separator"></div>
                                    <button type="button" class="mods-actions-item danger" id="btn-clear-workspace">
                                        <i data-lucide="trash-2"></i>
                                        <span>${window._t("clear_workspace")}</span>
                                    </button>
                                </div>
                            </div>
                        </div>
                    </div>
                    <div class="bundle-create-panel">
                        <div class="bundle-create-grid">
                            <label class="bundle-field-group">
                                <span class="bundle-field-label">${window._t("bundle_format")}</span>
                                <select id="bundle-format-select" class="bundle-field">
                                    <option value="Auto" selected>${window._t("bundle_format_auto")}</option>
                                    <option value="General">${window._t("bundle_format_general")}</option>
                                    <option value="DDS">${window._t("bundle_format_dds")}</option>
                                </select>
                            </label>
                            <div class="bundle-field-group bundle-field-group--grow">
                                <span class="bundle-field-label">${window._t("output_name")}</span>
                                <div class="bundle-input-clear-wrap">
                                    <input type="text" id="bundle-name-input" placeholder="MyAmazingBundle" class="bundle-field" value="${E(e.bundleName)}" title="${E(window._t(s?"bundle_edit_name_locked":"created_in_bundles_dir"))}" ${s?"disabled":""}>
                                    <button type="button" class="search-clear" id="bundle-name-clear" title="${E(window._t("clear_text"))}" aria-label="${E(window._t("clear_text"))}" ${e.bundleName&&!s?"":"hidden"}>
                                        <i data-lucide="x"></i>
                                    </button>
                                </div>
                            </div>
                            <label class="bundle-field-group">
                                <span class="bundle-field-label">${window._t("compression_level")}</span>
                                <select id="bundle-compression-select" class="bundle-field">
                                    <option value="Default" selected>${window._t("compression_default")}</option>
                                    <option value="1">${window._t("compression_level_1")}</option>
                                    <option value="2">${window._t("compression_level_2")}</option>
                                    <option value="3">${window._t("compression_level_3")}</option>
                                    <option value="4">${window._t("compression_level_4")}</option>
                                    <option value="5">${window._t("compression_level_5")}</option>
                                    <option value="6">${window._t("compression_level_6")}</option>
                                    <option value="7">${window._t("compression_level_7")}</option>
                                    <option value="8">${window._t("compression_level_8")}</option>
                                    <option value="9">${window._t("compression_level_9")}</option>
                                    <option value="0">${window._t("compression_level_0")}</option>
                                </select>
                            </label>
                        </div>
                        <div class="bundle-create-summary">
                            <span>${window._t("total_items")}: <strong>${a}</strong></span>
                            <span class="bundle-summary-sep">\xB7</span>
                            <span>${window._t("type")}: <strong id="bundle-type-summary">${r}</strong></span>
                        </div>
                    </div>
                </div>

                <div class="workspace-content">
                    <div class="bundle-file-entry-panel widget bundle-wizard-panel">
                        <div class="widget-header bundle-panel-header">
                            <h3>${window._t("file_entry")}</h3>
                            <div id="file-entry-header-toolbar" class="file-entry-header-toolbar">
                                ${e.inspectedBa2Path||e.inspectedFolderPath?Qn(e):""}
                            </div>
                            <span class="bundle-workspace-count">${window._t("total_items")}: ${a}</span>
                        </div>
                        <div class="widget-content bundle-file-entry-body">
                            <div class="staged-list file-entry-drop" id="staged-drop-zone">
                                <div id="ba2-inspector-root">
                                    ${ei(e)}
                                </div>
                            </div>
                            <div id="file-entry-path-footer" class="file-entry-path-footer">${Jn(e)}</div>
                        </div>
                    </div>
                </div>
            </div>
        `},renderInternalPicker(e,n){let i=(n?.mods??[]).filter(t=>t.type==="ba2"&&!t.isBundle),o=e.getStagedModCount();return`
            <div class="bundle-wizard workspace-view" style="padding: 24px; display: flex; flex-direction: column; gap: 24px; height: 100%;">
                <div class="mods-toolbar" style="background: var(--bg-surface); border: 1px solid var(--border-color); padding: 16px 24px; border-radius: 12px; display: flex; justify-content: space-between; align-items: center;">
                    <div class="toolbar-left" style="display: flex; align-items: center; gap: 16px;">
                        <button class="btn-icon" id="btn-close-picker" title="${window._t("finish_selecting")}">
                            <i data-lucide="arrow-left"></i>
                        </button>
                        <div class="header-with-icon" style="display: flex; align-items: center; gap: 12px;">
                            <h2 style="margin: 0; font-size: 1.25rem; font-weight: 700;">${window._t("select_internal_mods")}</h2>
                            <span class="badge" id="picker-count-badge" style="background: var(--primary-green); color: #121212;">${window._t("n_selected_badge",o)}</span>
                        </div>
                    </div>
                    <button class="btn primary small" id="btn-picker-done">${window._t("done")}</button>
                </div>

                <div class="picker-panel widget" style="flex: 1; display: flex; flex-direction: column; overflow: hidden;">
                    <div class="picker-list" style="flex: 1; overflow-y: auto; padding: 20px; display: grid; grid-template-columns: repeat(auto-fill, minmax(350px, 1fr)); gap: 12px; align-content: start;">
                        ${i.length===0?`
                            <div style="grid-column: 1/-1; padding: 80px; text-align: center; opacity: 0.5;">
                                <i data-lucide="package-search" style="width: 48px; height: 48px; margin-bottom: 16px;"></i>
                                <h3>${window._t("no_ba2_mods_found")}</h3>
                                <p>${window._t("ensure_internal_mods")}</p>
                            </div>
                        `:i.map(t=>{let a=e.isModStaged(t.originalName);return`
                                <div class="picker-item ${a?"selected":""}" data-name="${t.originalName}" style="padding: 16px; background: rgba(255,255,255,0.03); border-radius: 10px; border: 1px solid rgba(255,255,255,0.05); cursor: pointer; display: flex; align-items: center; gap: 16px;">
                                    <div class="picker-checkbox" style="width: 20px; height: 20px; border-radius: 4px; border: 2px solid ${a?"var(--primary-green)":"rgba(255,255,255,0.2)"}; background: ${a?"var(--primary-green)":"transparent"}; display: flex; align-items: center; justify-content: center;">
                                        ${a?'<i data-lucide="check" style="width: 14px; color: #121212;"></i>':""}
                                    </div>
                                    <div style="flex: 1; min-width: 0;">
                                        <div style="font-weight: 600; font-size: 1rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;">${t.name}</div>
                                        <div style="font-size: 0.75rem; color: var(--text-muted); opacity: 0.7;">${t.originalName}</div>
                                    </div>
                                </div>
                            `}).join("")}
                    </div>
                </div>
            </div>
        `}};function It(e){let n=atob(e||""),i=new Uint8Array(n.length);for(let o=0;o<n.length;o++)i[o]=n.charCodeAt(o);return i}function Me(e){let n=It(e);return new Float32Array(n.buffer,n.byteOffset,Math.floor(n.byteLength/4))}function co(e){let n=It(e);return new Uint32Array(n.buffer,n.byteOffset,Math.floor(n.byteLength/4))}function uo(e){let n=It(e);return new Int32Array(n.buffer,n.byteOffset,Math.floor(n.byteLength/4))}function fo(e){let n=It(e);return new Uint16Array(n.buffer,n.byteOffset,Math.floor(n.byteLength/2))}function po(e,n,i,o,t,a){let r=e[n],s=e[n+1],c=e[n+2],f=e[n+3],l=e[n+4],p=e[n+5],h=e[n+6],g=e[n+7],u=e[n+8],w=e[n+9],y=e[n+10],k=e[n+11],b=i[o],T=i[o+1],m=i[o+2],x=i[o+3],I=i[o+4],A=i[o+5],$=i[o+6],R=i[o+7],D=i[o+8],q=i[o+9],j=i[o+10],S=i[o+11];t[a]=r*b+s*I+c*D,t[a+1]=r*T+s*A+c*q,t[a+2]=r*m+s*$+c*j,t[a+3]=r*x+s*R+c*S+f,t[a+4]=l*b+p*I+h*D,t[a+5]=l*T+p*A+h*q,t[a+6]=l*m+p*$+h*j,t[a+7]=l*x+p*R+h*S+g,t[a+8]=u*b+w*I+y*D,t[a+9]=u*T+w*A+y*q,t[a+10]=u*m+w*$+y*j,t[a+11]=u*x+w*R+y*S+k}function un(e,n){let i=new Float32Array(16);for(let o=0;o<4;o++)for(let t=0;t<4;t++)i[o*4+t]=e[t]*n[o*4]+e[4+t]*n[o*4+1]+e[8+t]*n[o*4+2]+e[12+t]*n[o*4+3];return i}function mo(e,n,i){let o=Math.cos(i),t=Math.sin(i);return new Float32Array([o,t,0,0,-t,o,0,0,0,0,1,0,e-o*e+t*n,n-t*e-o*n,0,1])}function ho(e,n,i,o){let t=1/Math.tan(e/2),a=new Float32Array(16);return a[0]=t/Math.max(n,.01),a[5]=t,a[10]=(o+i)/(i-o),a[11]=-1,a[14]=2*o*i/(i-o),a}function wo(e,n,i){let o=ke(pt(e,n)),t=ke(qe(i,o)),a=qe(o,t);return new Float32Array([t[0],a[0],o[0],0,t[1],a[1],o[1],0,t[2],a[2],o[2],0,-Ct(t,e),-Ct(a,e),-Ct(o,e),1])}function pt(e,n){return[e[0]-n[0],e[1]-n[1],e[2]-n[2]]}function Ct(e,n){return e[0]*n[0]+e[1]*n[1]+e[2]*n[2]}function qe(e,n){return[e[1]*n[2]-e[2]*n[1],e[2]*n[0]-e[0]*n[2],e[0]*n[1]-e[1]*n[0]]}function ke(e){let n=Math.hypot(e[0],e[1],e[2])||1;return[e[0]/n,e[1]/n,e[2]/n]}var bo=`#version 300 es
precision highp float;
precision highp int;
layout(location=0) in vec3 aPos;
layout(location=1) in vec3 aNrm;
layout(location=2) in vec2 aUv;
layout(location=3) in vec4 aJoints;
layout(location=4) in vec4 aWeights;
uniform mat4 uMvp;
uniform float uPointSize;
uniform int uSkinned;
uniform highp sampler2D uBones;
uniform int uBoneCount;
uniform float uInflate;
out vec3 vNrm;
out vec3 vPos;
out vec2 vUv;

void fetchBone(int index, out vec4 r0, out vec4 r1, out vec4 r2) {
    int i = clamp(index, 0, max(uBoneCount - 1, 0));
    r0 = texelFetch(uBones, ivec2(i * 3, 0), 0);
    r1 = texelFetch(uBones, ivec2(i * 3 + 1, 0), 0);
    r2 = texelFetch(uBones, ivec2(i * 3 + 2, 0), 0);
}

void main() {
    vec3 pos = aPos;
    vec3 nrm = aNrm;
    if (uSkinned == 1 && uBoneCount > 0) {
        float wsum = aWeights.x + aWeights.y + aWeights.z + aWeights.w;
        if (wsum > 1e-5) {
            vec4 r0, r1, r2, s0 = vec4(0.0), s1 = vec4(0.0), s2 = vec4(0.0);
            fetchBone(int(aJoints.x + 0.5), r0, r1, r2); s0 += r0 * aWeights.x; s1 += r1 * aWeights.x; s2 += r2 * aWeights.x;
            fetchBone(int(aJoints.y + 0.5), r0, r1, r2); s0 += r0 * aWeights.y; s1 += r1 * aWeights.y; s2 += r2 * aWeights.y;
            fetchBone(int(aJoints.z + 0.5), r0, r1, r2); s0 += r0 * aWeights.z; s1 += r1 * aWeights.z; s2 += r2 * aWeights.z;
            fetchBone(int(aJoints.w + 0.5), r0, r1, r2); s0 += r0 * aWeights.w; s1 += r1 * aWeights.w; s2 += r2 * aWeights.w;
            vec4 hp = vec4(aPos, 1.0);
            pos = vec3(dot(s0, hp), dot(s1, hp), dot(s2, hp));
            nrm = vec3(dot(s0.xyz, aNrm), dot(s1.xyz, aNrm), dot(s2.xyz, aNrm));
        }
    }
    if (uInflate != 0.0 && dot(nrm, nrm) > 1e-12) pos += normalize(nrm) * uInflate;
    vNrm = nrm;
    vPos = pos;
    vUv = aUv;
    gl_Position = uMvp * vec4(pos, 1.0);
    gl_PointSize = uPointSize;
}`,vo=`#version 300 es
precision mediump float;
in vec3 vNrm;
in vec3 vPos;
in vec2 vUv;
uniform sampler2D uTex;
uniform int uHasTex;
uniform int uWire;
uniform int uLookMode;
uniform vec3 uLookColor;
uniform float uLookAlpha;
uniform float uLookStrength;
uniform vec3 uEye;
uniform int uMarkerPass;
uniform int uLookPattern;
uniform float uViewportH;
out vec4 oColor;
highp float damascusField(highp vec2 p) {
    p *= 4.0;
    highp vec2 q = p + 1.2 * vec2(sin(p.y * 1.7 + 1.3 * sin(p.x * 0.9)), sin(p.x * 1.5 + 1.1 * sin(p.y * 1.2)));
    highp vec2 r = q + 0.35 * vec2(sin(q.y * 3.9 + 0.7), sin(q.x * 3.3 + 2.1));
    return (r.y + 0.45 * sin(r.x * 1.3 + r.y * 0.4) + 0.18 * sin(r.x * 4.1 - r.y * 1.7)) * 12.0;
}
vec3 damascusColor(highp float g, highp float fw) {
    float aa = clamp(fw * 1.5, 0.02, 0.5);
    float light = smoothstep(0.5 - aa, 0.5 + aa, abs(fract(g) - 0.5) * 2.0);
    vec3 lightCol = fract(floor(g) * 0.5) > 0.25 ? mix(uLookColor, vec3(1.0), 0.55) : uLookColor;
    return mix(uLookColor * 0.10, lightCol, light);
}
void main() {
    highp vec2 screenP = 0.6 * vec2(gl_FragCoord.x, uViewportH - gl_FragCoord.y) / max(uViewportH, 1.0);
    highp float damascusG = damascusField(screenP);
    highp float damascusFw = fwidth(damascusG);
    vec3 n = normalize(vNrm);
    vec3 light = normalize(vec3(0.35, 0.55, 0.76));
    float lambert = max(dot(n, light), 0.0);
    vec3 base = uWire == 1 ? vec3(0.75, 0.82, 0.72) : (uHasTex == 1 ? texture(uTex, vUv).rgb : vec3(0.62, 0.64, 0.60));
    vec3 shaded = base * (0.28 + 0.72 * lambert);
    // Marker glyphs: flat selected color (matches FlatColor marker BGEM).
    if (uMarkerPass == 1) {
        oColor = vec4(uLookColor, 1.0);
        return;
    }
    // Solid: body replaced by the flat color.
    if (uLookMode == 1) {
        oColor = vec4(uLookColor, clamp(uLookAlpha, 0.05, 1.0));
        return;
    }
    // Outline hard-edge strips: flat color at full alpha (through walls).
    if (uLookMode == 2) {
        oColor = vec4(uLookColor, 1.0);
        return;
    }
    // Bright: lit body pushed hard toward the color (no fresnel).
    if (uLookMode == 3) {
        float t = clamp(0.45 + uLookStrength / 5.0, 0.5, 0.95);
        vec3 lit = mix(shaded, uLookColor, t) * (1.0 + t * 0.55);
        oColor = vec4(lit, 1.0);
        return;
    }
    // Rim: additive fresnel overlay (Player Vendors / All Enemies style).
    if (uLookMode == 4) {
        vec3 viewDir = normalize(uEye - vPos);
        float ndotv = abs(dot(n, viewDir));
        float fres = clamp(1.0 - ndotv, 0.0, 1.0);
        fres = pow(fres, 1.15);
        float a = clamp(uLookAlpha, 0.3, 1.0) * fres;
        oColor = vec4(uLookColor * (1.0 + 1.2 * uLookStrength) * fres, a);
        return;
    }
    if (uLookMode == 5) {
        vec3 c = uLookPattern == 1 ? damascusColor(damascusG, damascusFw) : uLookColor;
        oColor = vec4(c, clamp(uLookAlpha, 0.0, 1.0));
        return;
    }
    if (uLookMode == 6) {
        oColor = vec4(min(uLookColor * uLookStrength, vec3(1.0)), 1.0);
        return;
    }
    oColor = vec4(shaded, 1.0);
}`;function gi(e,n,i={}){let o=document.createElement("canvas");o.tabIndex=0,e.appendChild(o);let t=o.getContext("webgl2",{antialias:!0,alpha:!1,stencil:!0});if(!t)return e.textContent=typeof window._t=="function"?window._t("preview_webgl_unavailable"):"WebGL2 is not available.",{dispose(){},setWireframe(){},reset(){},setLook(){}};let a=Vo(t,bo,vo),r=t.getUniformLocation(a,"uMvp"),s=t.getUniformLocation(a,"uHasTex"),c=t.getUniformLocation(a,"uWire"),f=t.getUniformLocation(a,"uPointSize"),l=t.getUniformLocation(a,"uSkinned"),p=t.getUniformLocation(a,"uBones"),h=t.getUniformLocation(a,"uBoneCount"),g=t.getUniformLocation(a,"uTex"),u=t.getUniformLocation(a,"uLookMode"),w=t.getUniformLocation(a,"uLookColor"),y=t.getUniformLocation(a,"uLookAlpha"),k=t.getUniformLocation(a,"uLookStrength"),b=t.getUniformLocation(a,"uEye"),T=t.getUniformLocation(a,"uMarkerPass"),m=t.getUniformLocation(a,"uInflate"),x=t.getUniformLocation(a,"uLookPattern"),I=t.getUniformLocation(a,"uViewportH"),A=Array.isArray(i.background)&&i.background.length>=3?i.background.map(d=>Math.max(0,Math.min(1,Number(d)||0))):[.08,.075,.07],$=(n.textures||[]).map(d=>({url:d,tex:null,ready:!1})),R=(n.shapes||[]).map(d=>mn(t,d)),D=R.filter(d=>vi(d.name)),q=R.filter(d=>!vi(d.name)),j=[],S=[],C=0,z=[.15,1,.35],O=.55,J=1,N=!0,H=3,Y=0,W="none",X=1.5,L=mt,V="",G=!0,ce=!1,me=!1,Ce="block",_e=0,Ie=0,Pe=0,bt=0,vt=0,_t=0,it=0,xe=[0,0,0],gt=!1,Be=fn(n.markers,n.marker),yn="move",ge=typeof i.onMarkerEdit=="function"?i.onMarkerEdit:null,Te=null,Ye=new Float32Array(16);Ye[0]=Ye[5]=Ye[10]=Ye[15]=1;let He=new Float32Array(16);He[0]=He[5]=He[10]=He[15]=1;let Ti=q.some(d=>d.skinned),Z=n.animation&&n.animation.positions?{duration:Math.max(0,Number(n.animation.duration)||0),frameCount:Math.max(0,Number(n.animation.frameCount)||0),trimmed:!!n.animation.trimmed,frames:Me(n.animation.positions),matrices:n.animation.matrices?Me(n.animation.matrices):null,inverseBind:n.animation.inverseBind?Me(n.animation.inverseBind):null}:null,de=n.bones&&n.bones.positions?Ho(t,n.bones,{dynamic:!!Z}):null;$.forEach(d=>qo(t,d,()=>he()));let be=de?de.count:Z?.inverseBind?Math.floor(Z.inverseBind.length/12):0,Le=!!(Ti&&Z?.matrices&&Z?.inverseBind&&be>0),Ne=null,fe=Le?new Float32Array(be*12):null,pe=Le?new Float32Array(be*3*4):null;Le&&(Ne=t.createTexture(),t.bindTexture(t.TEXTURE_2D,Ne),t.texParameteri(t.TEXTURE_2D,t.TEXTURE_MIN_FILTER,t.NEAREST),t.texParameteri(t.TEXTURE_2D,t.TEXTURE_MAG_FILTER,t.NEAREST),t.texParameteri(t.TEXTURE_2D,t.TEXTURE_WRAP_S,t.CLAMP_TO_EDGE),t.texParameteri(t.TEXTURE_2D,t.TEXTURE_WRAP_T,t.CLAMP_TO_EDGE),t.texImage2D(t.TEXTURE_2D,0,t.RGBA32F,be*3,1,0,t.RGBA,t.FLOAT,null));let ae=_o(n),Li=[(ae.min[0]+ae.max[0])/2,(ae.min[1]+ae.max[1])/2,(ae.min[2]+ae.max[2])/2],xn=!!de&&q.length===0,De=Math.max(ae.max[0]-ae.min[0],ae.max[1]-ae.min[1],ae.max[2]-ae.min[2],xn?1:.001)*.5,Ue={yaw:.7,pitch:.45,distance:De/Math.tan(Math.PI/8)*1.15,center:Li.slice()},ne={yaw:Ue.yaw,pitch:Ue.pitch,distance:Ue.distance,center:Ue.center.slice()},Ee=!1,ot=!1,$e=!!(Z&&Z.frameCount>1&&Z.duration>0),at=!0,Fe=0,st=0,We=0,yt=de?new Float32Array(be*3):null,xt=Le?new Float32Array(be*12):null;function Ut(d){if(!Z||Z.frameCount<=0||be<=0)return;let _=Math.max(Z.duration,1e-6),B=Z.frameCount,P=d;at?P=(P%_+_)%_:P=Math.min(Math.max(P,0),_);let F=Math.max(B-1,1),M=B<=1?0:P/_*F,U=Math.min(B-1,Math.max(0,Math.floor(M))),ee=Math.min(B-1,U+1),se=M-U;if(de&&yt&&Z.frames){let oe=be*3,te=U*oe,re=ee*oe;for(let K=0;K<yt.length;K++){let Q=Z.frames[te+K]||0,ie=Z.frames[re+K]||Q;yt[K]=Q+(ie-Q)*se}t.bindBuffer(t.ARRAY_BUFFER,de.positions),t.bufferSubData(t.ARRAY_BUFFER,0,yt)}if(Le&&Z.matrices&&Z.inverseBind&&xt&&fe&&pe&&Ne){let oe=be*12,te=U*oe,re=ee*oe;for(let K=0;K<xt.length;K++){let Q=Z.matrices[te+K]||0,ie=Z.matrices[re+K]||Q;xt[K]=Q+(ie-Q)*se}for(let K=0;K<be;K++){po(xt,K*12,Z.inverseBind,K*12,fe,K*12);let Q=K*12,ie=K*12;pe[ie]=fe[Q],pe[ie+1]=fe[Q+1],pe[ie+2]=fe[Q+2],pe[ie+3]=fe[Q+3],pe[ie+4]=fe[Q+4],pe[ie+5]=fe[Q+5],pe[ie+6]=fe[Q+6],pe[ie+7]=fe[Q+7],pe[ie+8]=fe[Q+8],pe[ie+9]=fe[Q+9],pe[ie+10]=fe[Q+10],pe[ie+11]=fe[Q+11]}t.activeTexture(t.TEXTURE1),t.bindTexture(t.TEXTURE_2D,Ne),t.texSubImage2D(t.TEXTURE_2D,0,0,0,be*3,1,t.RGBA,t.FLOAT,pe)}}function Et(){return G&&!ce&&W!=="none"&&W!=="arrow"&&j.length>0&&!Ee}function Fi(){return ce&&W==="letter"&&j.length>0&&!Ee}function Mi(d){let _=34*Ve(X),B=xe[0],P=xe[1],F=xe[2]+_*.5,M=ke(pt(ne.center,d)),U=ke(qe(M,[0,0,1]));Number.isFinite(U[0])||(U=[1,0,0]);let ee=ke(qe(U,M));return new Float32Array([U[0],U[1],U[2],0,M[0],M[1],M[2],0,ee[0],ee[1],ee[2],0,B-(U[0]*B+M[0]*P+ee[0]*F),P-(U[1]*B+M[1]*P+ee[1]*F),F-(U[2]*B+M[2]*P+ee[2]*F),1])}function En(d){if(ot)return;st||(st=d);let _=Math.min(.1,(d-st)/1e3);st=d;let B=!1;$e&&Z&&(Fe+=_,!at&&Fe>=Z.duration&&(Fe=Z.duration,$e=!1),Ut(Fe),B=!0),Et()&&!Te&&(it=(it+_*(Math.PI*2/4))%(Math.PI*2),B=!0),B&&he(),$e||Et()?We=requestAnimationFrame(En):We=0}function Ot(){ot||We||!$e&&!Et()||(st=0,We=requestAnimationFrame(En))}function $n(){let d=e.getBoundingClientRect(),_=Math.min(window.devicePixelRatio||1,2),B=Math.max(1,Math.floor(d.width*_)),P=Math.max(1,Math.floor(d.height*_));(o.width!==B||o.height!==P)&&(o.width=B,o.height=P),he()}function zt(d){for(let _ of d)t.deleteBuffer(_.positions),t.deleteBuffer(_.normals),t.deleteBuffer(_.uvs),_.joints&&t.deleteBuffer(_.joints),_.weights&&t.deleteBuffer(_.weights),t.deleteBuffer(_.indices),t.deleteBuffer(_.lines),t.deleteVertexArray(_.vao);d.length=0}function $t(){zt(j),j=[]}function kt(){let d=S.filter(_=>!D.includes(_));zt(d),S=[]}function kn(d){let _=String(d||"").toLowerCase();return _==="letter"&&me&&Be&&Be.lettercenter?Be.lettercenter:Be&&Be[_]?Be[_]:null}function Ri(d){let _=kn(d),B=d==="arrow"||d==="icon"||d==="letter"?L-(_&&Number.isFinite(Number(_.gap))?Number(_.gap):mt):0;if(_&&Number.isFinite(Number(_.tx)))return[Number(_.tx)+_e,Number(_.ty)+Ie,Number(_.tz)+Pe+B];let P=(ae.min[0]+ae.max[0])*.5,F=(ae.min[1]+ae.max[1])*.5;if(d==="beam")return[P+_e,F+Ie,ae.min[2]+Pe];if(d==="letter"){let M=34*Ve(X),ee=(ae.min[2]+ae.max[2])*.5-M*.5;return[P+_e,F+Ie,ee+Pe+B]}return[P+_e,F+Ie,ae.max[2]+L+Pe]}function Ht(d){$t();let _=String(d||"none").toLowerCase();if(_!=="beam"&&_!=="arrow"&&_!=="icon"&&_!=="letter")return;if(j=So(_,ae,{markerHeight:X,markerGap:L,markerText:V,markerFont:Ce,markerCenter:me,markerFaceCamera:ce,markerOffsetX:_e,markerOffsetY:Ie,markerOffsetZ:Pe,markerRotPitch:bt,markerRotRoll:vt,markerRotYaw:_t,shapes:q,serverMarker:kn(_)}).map(P=>mn(t,{positions:Rt(P.positions),normals:Rt(P.normals),indices:hi(P.indices)})),xe=Ri(_),!gt){let P=Math.max(1,ae.max[2]-ae.min[2]),F=Ve(X),M=Math.max(P*.35+yi*F,De*.25),U=De/Math.tan(Math.PI/8)*1.15+M;ne.distance<U&&(ne.distance=U),gt=!0}}function Sn(){if(kt(),D.length){S=D.slice();return}if(C!==2){S=[];return}let d=0;for(let P of q){if(!P.rawPositions)continue;let F=hn(P.rawPositions);F>d&&(d=F)}let _=d>0?d*.15:0,B=[];for(let P of q){if(!P.rawPositions||!P.rawIndices||_>0&&hn(P.rawPositions)<_)continue;let F=zo(P.rawPositions,P.rawIndices,d);F&&B.push(mn(t,{name:"esp_outline",positions:Rt(F.positions),normals:Rt(F.normals),indices:hi(F.indices)}))}S=B}function Wt(d){if(!d){C=0,Y=0,W="none",X=1.5,L=mt,V="",G=!0,ce=!1,me=!1,Ce="block",_e=Ie=Pe=0,bt=vt=_t=0,gt=!1,$t(),D.length?(z=[1,.55,.12],O=.9,Sn()):kt(),he();return}let _=String(d.mode||"fill").toLowerCase();C=_==="fill"?1:_==="outline"?2:_==="bright"?3:_==="rim"?4:_==="stealth"?5:0,N=d.outline!==!1,H=Math.max(1,Math.min(7,Number(d.outlineWidth)||3)),Y=C===5&&String(d.pattern||"").toLowerCase()==="damascus"?1:0,z=[Math.max(0,Math.min(1,Number(d.r)||0)),Math.max(0,Math.min(1,Number(d.g)||0)),Math.max(0,Math.min(1,Number(d.b)||0))],O=C===5?Math.max(0,Math.min(1,Number(d.alpha)||0)):Math.max(.05,Math.min(1,Number(d.alpha)||.55)),J=Math.max(.15,Math.min(8,Number(d.strength)||1));let B=Ve(d.markerHeight),P=xi(d.markerGap),F=String(d.markerText||"").toUpperCase().replace(/[^A-Z0-9 ]/g,"").slice(0,16),M=String(d.marker||"none").toLowerCase(),U=Number(d.markerOffsetX),ee=Number(d.markerOffsetY),se=Number(d.markerOffsetZ),oe=Number(d.markerRotPitch),te=Number(d.markerRotRoll),re=Number(d.markerRotYaw),K=Number.isFinite(U)?U:0,Q=Number.isFinite(ee)?ee:0,ie=Number.isFinite(se)?se:0,ve=Number.isFinite(oe)?oe:0,Bn=Number.isFinite(te)?te:0,Nn=Number.isFinite(re)?re:0,Bi=B!==X,Ni=P!==L,Di=F!==V,Ui=M!==W,Oi=K!==_e||Q!==Ie||ie!==Pe||ve!==bt||Bn!==vt||Nn!==_t;X=B,L=P,V=F,G=d.markerSpin!==!1;let Dn=!!d.markerFaceCamera,zi=Dn!==ce;ce=Dn,ce&&(G=!1);let Un=!!d.markerCenter,On=Ei(d.markerFont),Hi=Un!==me,Wi=On!==Ce;me=Un,Ce=On,_e=K,Ie=Q,Pe=ie,bt=ve,vt=Bn,_t=Nn,C===2||D.length?Sn():kt(),W=M,W!=="none"?(Ui||Bi||Ni||Di||Oi||Hi||Wi||zi||j.length===0)&&Ht(W):(gt=!1,$t()),(!G||ce||W==="arrow")&&(it=0),he(),Ot()}function Ci(d){let _=String(d||"move").toLowerCase();yn=_==="updown"||_==="rotate"?_:"move",ge||(Te=null)}function Ii(d){Be=fn(null,d),W!=="none"&&Ht(W),he()}function Pi(d){Be=fn(d,null),W!=="none"&&Ht(W),he()}function An(d,_,B,P=Ye){let F=P,M=F[0]*d+F[4]*_+F[8]*B+F[12],U=F[1]*d+F[5]*_+F[9]*B+F[13],ee=F[3]*d+F[7]*_+F[11]*B+F[15];if(!Number.isFinite(ee)||Math.abs(ee)<1e-8)return null;let se=M/ee,oe=U/ee,te=o.getBoundingClientRect();return{x:(se*.5+.5)*te.width+te.left,y:(.5-oe*.5)*te.height+te.top}}function qt(d,_){if(!ge||W==="none"||!j.length)return!1;let B=He,P=1/0,F=1/0,M=-1/0,U=-1/0,ee=!1;for(let K of j){let Q=K.rawPositions;if(Q)for(let ie=0;ie+2<Q.length;ie+=3){let ve=An(Q[ie],Q[ie+1],Q[ie+2],B);ve&&(ee=!0,ve.x<P&&(P=ve.x),ve.y<F&&(F=ve.y),ve.x>M&&(M=ve.x),ve.y>U&&(U=ve.y))}}if(!ee){let K=An(xe[0],xe[1],xe[2],B);if(!K)return!1;let Q=28;return Math.abs(d-K.x)<=Q&&Math.abs(_-K.y)<=Q}let se=14,oe=32,te=M-P,re=U-F;if(te<oe){let K=(P+M)*.5;P=K-oe*.5,M=K+oe*.5}if(re<oe){let K=(F+U)*.5;F=K-oe*.5,U=K+oe*.5}return d>=P-se&&d<=M+se&&_>=F-se&&_<=U+se}function Vt(d,_){if(!ge||W==="none"){o.style.cursor="";return}if(Te){o.style.cursor="grabbing";return}o.style.cursor=qt(d,_)?"grab":""}function he(){if(ot)return;t.viewport(0,0,o.width,o.height),t.clearColor(A[0],A[1],A[2],1),t.clearStencil(0),t.clear(t.COLOR_BUFFER_BIT|t.DEPTH_BUFFER_BIT|t.STENCIL_BUFFER_BIT);let d=C===5&&!Ee;m&&t.uniform1f(m,0),d?(t.enable(t.STENCIL_TEST),t.stencilFunc(t.ALWAYS,1,255),t.stencilOp(t.KEEP,t.KEEP,t.REPLACE)):t.disable(t.STENCIL_TEST),t.enable(t.DEPTH_TEST),t.depthMask(!0),t.depthFunc(t.LESS),C===1||C===4||C===5||j.length||S.length?(t.enable(t.BLEND),t.blendFunc(t.SRC_ALPHA,t.ONE_MINUS_SRC_ALPHA)):t.disable(t.BLEND),t.useProgram(a);let _=pn(ne),B=wo(_,ne.center,[0,0,1]),P=ho(Math.PI/4,o.width/Math.max(o.height,1),Math.max(De*.01,.01),ne.distance+De*8),F=un(P,B);Ye.set(F),t.uniformMatrix4fv(r,!1,F),t.uniform1f(f,1),t.uniform1i(c,Ee?1:0),t.uniform1i(h,be),t.uniform3fv(w,z),t.uniform1f(y,O),t.uniform1f(k,J),x&&t.uniform1i(x,Y),I&&t.uniform1f(I,Math.max(o.height,1)),t.uniform3fv(b,_),t.uniform1i(T,0),g&&t.uniform1i(g,0),p&&t.uniform1i(p,1),Le&&Ne&&(t.activeTexture(t.TEXTURE1),t.bindTexture(t.TEXTURE_2D,Ne));for(let M of q){t.bindVertexArray(M.vao),t.uniform1i(l,Le&&M.skinned?1:0);let U=C===2||C===4?0:C;t.uniform1i(u,U),t.depthMask(!0),t.depthFunc(t.LESS);let ee=M.texture>=0?$[M.texture]:null;!Ee&&ee?.ready&&U!==1&&U!==5?(t.activeTexture(t.TEXTURE0),t.bindTexture(t.TEXTURE_2D,ee.tex),t.uniform1i(s,1)):t.uniform1i(s,0),Ee?(t.bindBuffer(t.ELEMENT_ARRAY_BUFFER,M.lines),t.drawElements(t.LINES,M.lineCount,t.UNSIGNED_INT,0)):(t.bindBuffer(t.ELEMENT_ARRAY_BUFFER,M.indices),t.drawElements(t.TRIANGLES,M.indexCount,t.UNSIGNED_INT,0))}if(d&&N){t.stencilFunc(t.NOTEQUAL,1,255),t.stencilOp(t.KEEP,t.KEEP,t.KEEP),t.disable(t.CULL_FACE),t.disable(t.DEPTH_TEST),t.depthMask(!1),t.uniform1i(u,6),t.uniform1i(s,0),t.uniform1f(m,De*.0045*H);for(let M of q)t.bindVertexArray(M.vao),t.uniform1i(l,Le&&M.skinned?1:0),t.bindBuffer(t.ELEMENT_ARRAY_BUFFER,M.indices),t.drawElements(t.TRIANGLES,M.indexCount,t.UNSIGNED_INT,0);t.uniform1f(m,0),t.enable(t.DEPTH_TEST),t.depthMask(!0),t.depthFunc(t.LESS)}if(t.disable(t.STENCIL_TEST),S.length&&!Ee&&(C===2||D.length)){t.disable(t.CULL_FACE),t.disable(t.DEPTH_TEST),t.depthMask(!1),t.enable(t.BLEND),t.blendFunc(t.SRC_ALPHA,t.ONE_MINUS_SRC_ALPHA),t.uniform1i(u,2),t.uniform1i(T,0),t.uniform1i(l,0),t.uniform1i(s,0);for(let M of S)t.bindVertexArray(M.vao),t.bindBuffer(t.ELEMENT_ARRAY_BUFFER,M.indices),t.drawElements(t.TRIANGLES,M.indexCount,t.UNSIGNED_INT,0);t.enable(t.DEPTH_TEST),t.depthMask(!0),t.depthFunc(t.LESS)}if(C===4&&!Ee){t.disable(t.CULL_FACE),t.disable(t.DEPTH_TEST),t.depthMask(!1),t.enable(t.BLEND),t.blendFunc(t.SRC_ALPHA,t.ONE),t.uniform1i(u,4),t.uniform1i(T,0),t.uniform1i(s,0);for(let M of q)t.bindVertexArray(M.vao),t.uniform1i(l,Le&&M.skinned?1:0),t.bindBuffer(t.ELEMENT_ARRAY_BUFFER,M.indices),t.drawElements(t.TRIANGLES,M.indexCount,t.UNSIGNED_INT,0);t.enable(t.DEPTH_TEST),t.depthMask(!0),t.depthFunc(t.LESS),t.blendFunc(t.SRC_ALPHA,t.ONE_MINUS_SRC_ALPHA)}if(j.length&&!Ee){t.disable(t.CULL_FACE),t.disable(t.DEPTH_TEST),t.enable(t.BLEND),t.blendFunc(t.SRC_ALPHA,t.ONE_MINUS_SRC_ALPHA),t.uniform1i(T,1),t.uniform1i(l,0),t.uniform1i(s,0);let M=F;if(Fi())M=un(F,Mi(_));else if(Et()&&it!==0){let U=mo(xe[0],xe[1],it);M=un(F,U)}He.set(M),t.uniformMatrix4fv(r,!1,M);for(let U of j)t.bindVertexArray(U.vao),t.bindBuffer(t.ELEMENT_ARRAY_BUFFER,U.indices),t.drawElements(t.TRIANGLES,U.indexCount,t.UNSIGNED_INT,0);t.uniformMatrix4fv(r,!1,F),t.uniform1i(T,0),t.enable(t.DEPTH_TEST),t.depthMask(!0),t.depthFunc(t.LESS)}else He.set(F);de&&(t.bindVertexArray(de.vao),t.uniform1i(l,0),t.uniform1i(s,0),t.uniform1i(c,1),t.uniform1i(u,0),t.uniform1f(f,1),t.bindBuffer(t.ELEMENT_ARRAY_BUFFER,de.lines),t.drawElements(t.LINES,de.lineCount,t.UNSIGNED_INT,0),t.uniform1f(f,xn?10:6),t.drawArrays(t.POINTS,0,de.count)),t.bindVertexArray(null)}i.look?Wt(i.look):D.length&&Wt(null);let Tn=new ResizeObserver($n);Tn.observe(e);let St=!1,At=!1,Gt=0,Kt=0;function Xt(){let d=pn(ne),_=ke(pt(ne.center,d)),B=ke(qe(_,[0,0,1])),P=qe(B,_);return{right:B,up:P}}function rt(d,_){let{right:B,up:P}=Xt(),F=ne.distance*.002;ne.center[0]+=(-d*B[0]+_*P[0])*F,ne.center[1]+=(-d*B[1]+_*P[1])*F,ne.center[2]+=(-d*B[2]+_*P[2])*F}function Yt(d,_,B){let P=Math.max(De*.05,Math.min(De*40,ne.distance*d)),F=P/ne.distance;if(_!=null&&B!=null){let M=o.getBoundingClientRect(),U=(_-M.left)/Math.max(M.width,1)*2-1,ee=1-(B-M.top)/Math.max(M.height,1)*2,{right:se,up:oe}=Xt(),te=ne.distance*Math.tan(Math.PI/8),re=o.width/Math.max(o.height,1),K=1-F;ne.center[0]+=(se[0]*U*te*re+oe[0]*ee*te)*K,ne.center[1]+=(se[1]*U*te*re+oe[1]*ee*te)*K,ne.center[2]+=(se[2]*U*te*re+oe[2]*ee*te)*K}ne.distance=P}let Ln=d=>{d.preventDefault(),d.stopPropagation(),St=!0,At=d.button===1||d.button===2,Te=null,d.button===0&&ge&&W!=="none"&&qt(d.clientX,d.clientY)?(Te={tool:yn,shift:!!d.shiftKey},o.style.cursor="grabbing"):d.button===0&&d.shiftKey&&(At=!0),Gt=d.clientX,Kt=d.clientY,o.focus(),o.setPointerCapture&&o.setPointerCapture(d.pointerId)},Fn=d=>{if(!St){Vt(d.clientX,d.clientY);return}let _=d.clientX-Gt,B=d.clientY-Kt;if(Gt=d.clientX,Kt=d.clientY,Te&&ge&&W!=="none"){let P=pn(ne),F=ke(pt(ne.center,P)),M=pt(xe,P),U=Math.max(Ct(M,F),1),ee=o.getBoundingClientRect().height||o.height,se=2*U*Math.tan(Math.PI/8)/Math.max(ee,1),oe=!!d.shiftKey;if(Te.tool==="updown")ge({markerGapDelta:-B*se});else if(Te.tool==="rotate")ge(oe?{markerRotRollDelta:_*.5}:{markerRotYawDelta:_*.5,markerRotPitchDelta:-B*.5});else if(oe){let te=ke(qe(F,[0,0,1])),re=ke([F[0],F[1],0]);Number.isFinite(te[0])||(te=[1,0,0]),Number.isFinite(re[0])||(re=[0,1,0]),ge({markerOffsetXDelta:(_*te[0]-B*re[0])*se,markerOffsetYDelta:(_*te[1]-B*re[1])*se})}else{let{right:te,up:re}=Xt();ge({markerOffsetXDelta:(_*te[0]-B*re[0])*se,markerOffsetYDelta:(_*te[1]-B*re[1])*se,markerOffsetZDelta:(_*te[2]-B*re[2])*se})}return}At?rt(_,B):(ne.yaw+=_*.01,ne.pitch=Math.max(-1.2,Math.min(1.2,ne.pitch+B*.01))),he()},Mn=d=>{St=!1,At=!1,Te=null,d&&Number.isFinite(d.clientX)?Vt(d.clientX,d.clientY):o.style.cursor=ge&&W!=="none"?"grab":""},Rn=d=>{d.preventDefault(),d.stopPropagation(),Yt(d.deltaY>0?1.1:.9,d.clientX,d.clientY),he()},Cn=d=>{d.preventDefault(),d.stopPropagation()},In=d=>{if(d.key==="ArrowLeft")rt(-24,0);else if(d.key==="ArrowRight")rt(24,0);else if(d.key==="ArrowUp")rt(0,-24);else if(d.key==="ArrowDown")rt(0,24);else if(d.key==="+"||d.key==="=")Yt(.9);else if(d.key==="-"||d.key==="_")Yt(1.1);else return;d.preventDefault(),he()},jt=d=>{if(typeof i.onDoubleClick=="function"){i.onDoubleClick(d);return}ne.yaw=Ue.yaw,ne.pitch=Ue.pitch,ne.distance=Ue.distance,ne.center=Ue.center.slice(),he()},Pn=d=>{St||Vt(d.clientX,d.clientY)};return o.addEventListener("pointerdown",Ln),window.addEventListener("pointermove",Fn),window.addEventListener("pointerup",Mn),o.addEventListener("pointermove",Pn),o.addEventListener("wheel",Rn,{passive:!1}),o.addEventListener("contextmenu",Cn),o.addEventListener("keydown",In),o.addEventListener("dblclick",jt),Z&&Ut(0),$n(),Ot(),{setWireframe(d){Ee=!!d,he()},setLook:Wt,setTool:Ci,hitMarker:qt,setServerMarker:Ii,setServerMarkers:Pi,reset:jt,hasAnimation:!!Z,getDuration(){return Z?Z.duration:0},getTime(){return Fe},isPlaying(){return $e},isLooping(){return at},isTrimmed(){return!!Z?.trimmed},play(){Z&&(!at&&Fe>=Z.duration&&(Fe=0),$e=!0,Ot())},pause(){$e=!1},toggle(){return Z?($e?this.pause():this.play(),$e):!1},setLoop(d){at=!!d},seek(d){if(!Z)return;let _=Math.max(Z.duration,0);Fe=Math.min(Math.max(Number(d)||0,0),_),Ut(Fe),he()},dispose(){if(ot)return;ot=!0,$e=!1,We&&cancelAnimationFrame(We),We=0,Tn.disconnect(),o.removeEventListener("pointerdown",Ln),window.removeEventListener("pointermove",Fn),window.removeEventListener("pointerup",Mn),o.removeEventListener("pointermove",Pn),o.removeEventListener("wheel",Rn),o.removeEventListener("contextmenu",Cn),o.removeEventListener("keydown",In),o.removeEventListener("dblclick",jt),$t(),kt(),zt(D);for(let _ of q)t.deleteBuffer(_.positions),t.deleteBuffer(_.normals),t.deleteBuffer(_.uvs),_.joints&&t.deleteBuffer(_.joints),_.weights&&t.deleteBuffer(_.weights),t.deleteBuffer(_.indices),t.deleteBuffer(_.lines),t.deleteVertexArray(_.vao);de&&(t.deleteBuffer(de.positions),t.deleteBuffer(de.normals),t.deleteBuffer(de.uvs),t.deleteBuffer(de.lines),t.deleteVertexArray(de.vao));for(let _ of $)_.tex&&t.deleteTexture(_.tex);Ne&&t.deleteTexture(Ne),t.deleteProgram(a);let d=t.getExtension("WEBGL_lose_context");d&&d.loseContext(),o.remove()}}}function _o(e){let n=e?.bounds;if(n?.min&&n?.max&&Number.isFinite(n.min[0])&&Number.isFinite(n.max[0]))return{min:n.min.slice(0,3),max:n.max.slice(0,3)};let i=[1/0,1/0,1/0],o=[-1/0,-1/0,-1/0],t=!1;for(let a of e?.shapes||[]){let r=a._decoded?.positions||(a.positions?Me(a.positions):null);if(!(!r||r.length<3))for(let s=0;s+2<r.length;s+=3)t=!0,i[0]=Math.min(i[0],r[s]),i[1]=Math.min(i[1],r[s+1]),i[2]=Math.min(i[2],r[s+2]),o[0]=Math.max(o[0],r[s]),o[1]=Math.max(o[1],r[s+1]),o[2]=Math.max(o[2],r[s+2])}return t?{min:i,max:o}:{min:[0,0,0],max:[1,1,1]}}function Rt(e){let n=new Uint8Array(e.buffer,e.byteOffset,e.byteLength),i="";for(let o=0;o<n.length;o++)i+=String.fromCharCode(n[o]);return btoa(i)}function hi(e){let n=new Uint8Array(e.buffer,e.byteOffset,e.byteLength),i="";for(let o=0;o<n.length;o++)i+=String.fromCharCode(n[o]);return btoa(i)}var wi=.5,go=4,wn=1.5,yi=127,yo=38,xo=12,mt=32;function Ve(e){let n=Number(e);return!Number.isFinite(n)||n<wi?wn:Math.max(wi,Math.min(go,n))}function xi(e){let n=Number(e);return Number.isFinite(n)?Math.max(0,Math.min(512,n)):mt}function fn(e,n){let i={};if(e&&typeof e=="object")for(let[o,t]of Object.entries(e))!t||typeof t!="object"||(i[String(o).toLowerCase()]=t);if(n&&typeof n=="object"&&Number.isFinite(Number(n.tx))){let o=String(n.kind||"arrow").toLowerCase();i[o]||(i[o]=n)}return i}function Eo(e,n,i){let o=(Number(e)||0)*Math.PI/180,t=(Number(n)||0)*Math.PI/180,a=(Number(i)||0)*Math.PI/180,r=Math.cos(a),s=Math.sin(a),c=Math.cos(o),f=Math.sin(o),l=Math.cos(t),p=Math.sin(t);return{R0:r*c,R1:r*f*p-s*l,R2:r*f*l+s*p,R3:s*c,R4:s*f*p+r*l,R5:s*f*l-r*p,R6:-f,R7:c*p,R8:c*l}}function $o(e,n,i,o,t,a){let{R0:r,R1:s,R2:c,R3:f,R4:l,R5:p,R6:h,R7:g,R8:u}=i;for(let w=0;w+2<e.length;w+=3){let y=e[w],k=e[w+1],b=e[w+2];if(e[w]=r*y+s*k+c*b+o,e[w+1]=f*y+l*k+p*b+t,e[w+2]=h*y+g*k+u*b+a,n&&w+2<n.length){let T=n[w],m=n[w+1],x=n[w+2];n[w]=r*T+s*m+c*x,n[w+1]=f*T+l*m+p*x,n[w+2]=h*T+g*m+u*x}}}var ko=3e4;function So(e,n,i={}){let o=i.serverMarker,t=Math.max(1,n.max[0]-n.min[0],n.max[1]-n.min[1]),a=Math.max(1,n.max[2]-n.min[2]),r=Ve(i.markerHeight),s=xi(i.markerGap),c=o&&Number.isFinite(Number(o.gap))?Number(o.gap):mt,f=e==="arrow"||e==="icon"||e==="letter"?s-c:0,l=o&&Number.isFinite(Number(o.topZ))?Number(o.topZ):n.max[2],p=(n.min[0]+n.max[0])*.5,h=(n.min[1]+n.max[1])*.5,g,u;if(e==="beam"){let A=Math.max(2,4*r),$=ko;g=new Float32Array([-A,-A,0,A,-A,0,A,A,0,-A,A,0,-A,-A,$,A,-A,$,A,A,$,-A,A,$]),u=new Uint32Array([0,1,2,0,2,3,4,6,5,4,7,6,0,4,5,0,5,1,1,5,6,1,6,2,2,6,7,2,7,3,3,7,4,3,4,0])}else if(e==="arrow"){let A=Co(0,0,0,r);g=A.positions,u=A.indices}else if(e==="letter"){let A=Fo(i.markerText||"",0,0,0,t,a,r,i.markerFont);g=A.positions,u=A.indices}else{let A=Ao(i.shapes||[],0,0,0);if(A)g=A.positions,u=A.indices;else{let $=16*r,R=24*r;g=new Float32Array([-$,0,0,$,0,0,$,0,R,-$,0,R]),u=new Uint32Array([0,1,2,0,2,3])}}let w=Mo(g,u),y=Number(i.markerOffsetX)||0,k=Number(i.markerOffsetY)||0,b=Number(i.markerOffsetZ)||0,T,m,x;if(o&&Number.isFinite(Number(o.tx)))T=Number(o.tx),m=Number(o.ty),x=Number(o.tz)+f;else if(e==="beam")T=p,m=h,x=n.min[2];else if(e==="letter"){let A=34*r,$=(n.min[2]+n.max[2])*.5;T=p,m=h,x=$-A*.5+f}else T=p,m=h,x=l+s;let I=Eo(i.markerRotPitch,i.markerRotRoll,i.markerRotYaw);return $o(g,w,I,T+y,m+k,x+b),[{positions:g,normals:w,indices:u}]}function Ao(e,n,i,o){let t=[],a=[];for(let b of e){if(b.skinned||!b.rawPositions||!b.rawIndices)continue;let T=t.length/3,m=b.rawPositions;for(let x=0;x<m.length;x++)t.push(m[x]);for(let x=0;x<b.rawIndices.length;x++)a.push(T+b.rawIndices[x])}if(t.length<9||a.length<3)return null;let r=1/0,s=1/0,c=1/0,f=-1/0,l=-1/0,p=-1/0;for(let b=0;b+2<t.length;b+=3)r=Math.min(r,t[b]),f=Math.max(f,t[b]),s=Math.min(s,t[b+1]),l=Math.max(l,t[b+1]),c=Math.min(c,t[b+2]),p=Math.max(p,t[b+2]);let h=(r+f)*.5,g=(s+l)*.5,u=(c+p)*.5,w=1/3,y=(p-c)*.5*w,k=new Float32Array(t.length);for(let b=0;b+2<t.length;b+=3)k[b]=(t[b]-h)*w+n,k[b+1]=(t[b+1]-g)*w+i,k[b+2]=(t[b+2]-u)*w+y+o;return{positions:k,indices:new Uint32Array(a)}}var To={0:[[.28,.9,.72,.9],[.28,.9,.16,.78],[.72,.9,.84,.78],[.16,.78,.16,.22],[.84,.78,.84,.22],[.16,.22,.28,.1],[.84,.22,.72,.1],[.28,.1,.72,.1],[.32,.22,.68,.78]],1:[[.5,.1,.5,.9],[.3,.75,.5,.9],[.3,.1,.7,.1]],2:[[.2,.78,.32,.9],[.32,.9,.68,.9],[.68,.9,.8,.78],[.8,.78,.8,.62],[.8,.62,.2,.1],[.2,.1,.84,.1]],3:[[.22,.9,.68,.9],[.68,.9,.8,.78],[.8,.78,.8,.62],[.8,.62,.58,.5],[.4,.5,.58,.5],[.58,.5,.82,.38],[.82,.38,.82,.22],[.82,.22,.68,.1],[.22,.1,.68,.1]],4:[[.15,.9,.15,.5],[.15,.5,.85,.5],[.7,.9,.7,.1]],5:[[.8,.9,.22,.9],[.22,.9,.22,.55],[.22,.55,.62,.55],[.62,.55,.82,.42],[.82,.42,.82,.22],[.82,.22,.68,.1],[.22,.1,.68,.1]],6:[[.78,.9,.32,.9],[.32,.9,.18,.76],[.18,.76,.18,.22],[.18,.22,.3,.1],[.3,.1,.7,.1],[.7,.1,.84,.24],[.84,.24,.84,.42],[.84,.42,.7,.52],[.18,.52,.7,.52]],7:[[.15,.9,.85,.9],[.85,.9,.4,.1]],8:[[.28,.9,.72,.9],[.28,.9,.16,.78],[.72,.9,.84,.78],[.16,.78,.16,.62],[.84,.78,.84,.62],[.16,.62,.32,.5],[.84,.62,.68,.5],[.32,.5,.68,.5],[.32,.5,.16,.38],[.68,.5,.84,.38],[.16,.38,.16,.22],[.84,.38,.84,.22],[.16,.22,.28,.1],[.84,.22,.72,.1],[.28,.1,.72,.1]],9:[[.22,.1,.68,.1],[.68,.1,.82,.24],[.82,.24,.82,.78],[.82,.78,.68,.9],[.32,.9,.68,.9],[.32,.9,.18,.76],[.18,.76,.18,.58],[.18,.58,.32,.48],[.32,.48,.82,.48]],A:[[.15,.1,.5,.9],[.85,.1,.5,.9],[.3,.4,.7,.4]],B:[[.16,.1,.16,.9],[.16,.9,.62,.9],[.62,.9,.76,.78],[.76,.78,.76,.62],[.76,.62,.58,.5],[.16,.5,.58,.5],[.58,.5,.84,.38],[.84,.38,.84,.22],[.84,.22,.68,.1],[.16,.1,.68,.1]],C:[[.82,.78,.68,.9],[.32,.9,.68,.9],[.32,.9,.18,.76],[.18,.76,.18,.24],[.18,.24,.32,.1],[.32,.1,.68,.1],[.68,.1,.82,.22]],D:[[.16,.1,.16,.9],[.16,.9,.58,.9],[.58,.9,.82,.72],[.82,.72,.82,.28],[.82,.28,.58,.1],[.16,.1,.58,.1]],E:[[.2,.1,.2,.9],[.2,.9,.85,.9],[.2,.5,.7,.5],[.2,.1,.85,.1]],F:[[.2,.1,.2,.9],[.2,.9,.85,.9],[.2,.5,.7,.5]],G:[[.82,.78,.68,.9],[.32,.9,.68,.9],[.32,.9,.18,.76],[.18,.76,.18,.24],[.18,.24,.32,.1],[.32,.1,.72,.1],[.72,.1,.84,.24],[.84,.24,.84,.48],[.55,.48,.84,.48]],H:[[.2,.1,.2,.9],[.8,.1,.8,.9],[.2,.5,.8,.5]],I:[[.5,.1,.5,.9],[.25,.9,.75,.9],[.25,.1,.75,.1]],J:[[.4,.9,.78,.9],[.78,.9,.78,.28],[.78,.28,.62,.1],[.38,.1,.62,.1],[.38,.1,.22,.26]],K:[[.2,.1,.2,.9],[.2,.5,.85,.9],[.2,.5,.85,.1]],L:[[.2,.1,.2,.9],[.2,.1,.85,.1]],M:[[.15,.1,.15,.9],[.15,.9,.5,.5],[.5,.5,.85,.9],[.85,.9,.85,.1]],N:[[.2,.1,.2,.9],[.2,.9,.8,.1],[.8,.1,.8,.9]],O:[[.28,.9,.72,.9],[.28,.9,.16,.78],[.72,.9,.84,.78],[.16,.78,.16,.22],[.84,.78,.84,.22],[.16,.22,.28,.1],[.84,.22,.72,.1],[.28,.1,.72,.1]],P:[[.16,.1,.16,.9],[.16,.9,.62,.9],[.62,.9,.78,.78],[.78,.78,.78,.6],[.78,.6,.62,.5],[.16,.5,.62,.5]],Q:[[.28,.9,.72,.9],[.28,.9,.16,.78],[.72,.9,.84,.78],[.16,.78,.16,.24],[.84,.78,.84,.24],[.16,.24,.28,.12],[.84,.24,.72,.12],[.28,.12,.72,.12],[.55,.32,.86,.04]],R:[[.16,.1,.16,.9],[.16,.9,.62,.9],[.62,.9,.78,.78],[.78,.78,.78,.6],[.78,.6,.62,.5],[.16,.5,.62,.5],[.45,.5,.84,.1]],S:[[.8,.78,.66,.9],[.34,.9,.66,.9],[.34,.9,.2,.78],[.2,.78,.2,.62],[.2,.62,.34,.52],[.34,.52,.66,.52],[.66,.52,.8,.4],[.8,.4,.8,.22],[.8,.22,.66,.1],[.2,.1,.66,.1]],T:[[.15,.9,.85,.9],[.5,.9,.5,.1]],U:[[.18,.9,.18,.28],[.18,.28,.32,.1],[.32,.1,.68,.1],[.68,.1,.82,.28],[.82,.28,.82,.9]],V:[[.15,.9,.5,.1],[.85,.9,.5,.1]],W:[[.1,.9,.3,.1],[.3,.1,.5,.5],[.5,.5,.7,.1],[.7,.1,.9,.9]],X:[[.15,.1,.85,.9],[.15,.9,.85,.1]],Y:[[.15,.9,.5,.5],[.85,.9,.5,.5],[.5,.5,.5,.1]],Z:[[.15,.9,.85,.9],[.85,.9,.15,.1],[.15,.1,.85,.1]]};function Ei(e){let n=String(e||"").trim().toLowerCase();return n==="rounded"||n==="thin"?n:"block"}function Lo(e,n){return e==="thin"?Math.max(.8,n*.07):e==="rounded"?Math.max(1.6,n*.15):Math.max(1.4,n*.13)}function bi(e,n,i,o,t,a){if(a<1e-4)return;let r=8,s=e.length/3;e.push(i,o,t);let c=e.length/3;for(let f=0;f<r;f++){let l=f*Math.PI*2/r;e.push(i+Math.cos(l)*a,o,t+Math.sin(l)*a)}for(let f=0;f<r;f++)n.push(s,c+f,c+(f+1)%r)}function Fo(e,n,i,o,t,a,r=wn,s="block"){let c=Ve(r),f=Ei(s),l=String(e||"").toUpperCase().replace(/[^A-Z0-9 ]/g,"").slice(0,16).split("");if(!l.length){let m=18*c,x=36*c;return{positions:new Float32Array([n-m,i,o,n+m,i,o,n+m,i,o+x,n-m,i,o+x]),indices:new Uint32Array([0,1,2,0,2,3])}}let p=20*c,h=p*.22,g=34*c,u=Lo(f,p),w=l.length*p+Math.max(0,l.length-1)*h,y=n-w*.5,k=[],b=[],T=(m,x,I,A)=>{let $=I-m,R=A-x,D=Math.hypot($,R)||1,q=u*.35,j=$/D,S=R/D,C=m-j*q,z=x-S*q,O=I+j*q,J=A+S*q,N=-S*(u*.5),H=j*(u*.5),Y=k.length/3;if(k.push(C-N,i,z-H,C+N,i,z+H,O+N,i,J+H,O-N,i,J-H),b.push(Y,Y+1,Y+2,Y,Y+2,Y+3),f==="rounded"){let W=u*.5;bi(k,b,m,i,x,W),bi(k,b,I,i,A,W)}};for(let m=0;m<l.length;m++){let x=l[m];if(x===" ")continue;let I=To[x]||[],A=y+m*(p+h);for(let $ of I)T(A+$[0]*p,o+$[1]*g,A+$[2]*p,o+$[3]*g)}if(k.length<9){let m=Math.max(12,t*.14),x=Math.max(28,a*.28);return{positions:new Float32Array([n-m,i,o,n+m,i,o,n+m,i,o+x,n-m,i,o+x]),indices:new Uint32Array([0,1,2,0,2,3])}}return{positions:new Float32Array(k),indices:new Uint32Array(b)}}function Mo(e,n){let i=new Float32Array(e.length/3*3);for(let o=0;o+2<n.length;o+=3){let t=n[o],a=n[o+1],r=n[o+2],s=e[a*3]-e[t*3],c=e[a*3+1]-e[t*3+1],f=e[a*3+2]-e[t*3+2],l=e[r*3]-e[t*3],p=e[r*3+1]-e[t*3+1],h=e[r*3+2]-e[t*3+2],g=c*h-f*p,u=f*l-s*h,w=s*p-c*l;for(let y of[t,a,r])i[y*3]+=g,i[y*3+1]+=u,i[y*3+2]+=w}for(let o=0;o<i.length;o+=3){let t=Math.hypot(i[o],i[o+1],i[o+2]);t<1e-6?(i[o]=0,i[o+1]=0,i[o+2]=1):(i[o]/=t,i[o+1]/=t,i[o+2]/=t)}return i}function pn(e){let n=Math.cos(e.pitch),i=Math.sin(e.pitch);return[e.center[0]+e.distance*n*Math.sin(e.yaw),e.center[1]+e.distance*n*Math.cos(e.yaw),e.center[2]+e.distance*i]}function Ro(e){if(e._decoded)return e._decoded;let n=Me(e.positions),i=Math.floor(n.length/3),o=e.normals?Me(e.normals):null;if(!o||o.length<i*3){o=new Float32Array(i*3);for(let h=0;h<i;h++)o[h*3+2]=1}let t=e.uvs?Me(e.uvs):null;(!t||t.length<i*2)&&(t=new Float32Array(i*2));let a=co(e.indices),r=Wo(a),s=e.joints?fo(e.joints):null,c=e.weights?Me(e.weights):null,f=!!(s&&c&&s.length>=i*4&&c.length>=i*4),l=new Float32Array(i*4),p=new Float32Array(i*4);if(f)for(let h=0;h<i*4;h++)l[h]=s[h],p[h]=c[h];return e._decoded={positions:n,normals:o,uvs:t,indices:a,lines:r,joints:l,weights:p,skinned:f},e._decoded}function mn(e,n){let{positions:i,normals:o,uvs:t,indices:a,lines:r,joints:s,weights:c,skinned:f}=Ro(n),l=e.createVertexArray();e.bindVertexArray(l);let p=ye(e,e.ARRAY_BUFFER,i);e.enableVertexAttribArray(0),e.vertexAttribPointer(0,3,e.FLOAT,!1,0,0);let h=ye(e,e.ARRAY_BUFFER,o);e.enableVertexAttribArray(1),e.vertexAttribPointer(1,3,e.FLOAT,!1,0,0);let g=ye(e,e.ARRAY_BUFFER,t);e.enableVertexAttribArray(2),e.vertexAttribPointer(2,2,e.FLOAT,!1,0,0);let u=ye(e,e.ARRAY_BUFFER,s);e.enableVertexAttribArray(3),e.vertexAttribPointer(3,4,e.FLOAT,!1,0,0);let w=ye(e,e.ARRAY_BUFFER,c);e.enableVertexAttribArray(4),e.vertexAttribPointer(4,4,e.FLOAT,!1,0,0);let y=ye(e,e.ELEMENT_ARRAY_BUFFER,a),k=ye(e,e.ELEMENT_ARRAY_BUFFER,r);return e.bindVertexArray(null),{name:String(n.name||""),vao:l,positions:p,normals:h,uvs:g,joints:u,weights:w,indices:y,lines:k,indexCount:a.length,lineCount:r.length,texture:Number.isInteger(n.texture)?n.texture:-1,skinned:f,rawPositions:i,rawNormals:o,rawIndices:a,rawJoints:f&&n.joints?n.joints:null,rawWeights:f&&n.weights?n.weights:null}}function vi(e){let n=String(e||"").trim().toLowerCase();return n==="esp_outline"||n==="esp_rim"}function hn(e){if(!e||e.length<3)return 0;let n=1/0,i=1/0,o=1/0,t=-1/0,a=-1/0,r=-1/0,s=Math.floor(e.length/3);for(let c=0;c<s;c++){let f=e[c*3],l=e[c*3+1],p=e[c*3+2];f<n&&(n=f),l<i&&(i=l),p<o&&(o=p),f>t&&(t=f),l>a&&(a=l),p>r&&(r=p)}return Math.max(t-n,a-i,r-o,0)}function Co(e,n,i,o=wn){let t=Ve(o),a=i+35*t,r=i+47*t,s=i+yi*t,c=yo*.5*t,f=9*t,l=xo*.5*t,p=[e,n+l,i,e+c,n+l,a,e+f,n+l,r,e+f,n+l,s,e-f,n+l,s,e-f,n+l,r,e-c,n+l,a,e,n-l,i,e+c,n-l,a,e+f,n-l,r,e+f,n-l,s,e-f,n-l,s,e-f,n-l,r,e-c,n-l,a],h=[0,1,6,2,3,4,2,4,5,1,2,5,1,5,6,7,13,8,9,11,10,9,12,11,8,12,9,8,13,12,0,7,8,0,8,1,1,8,9,1,9,2,2,9,10,2,10,3,3,10,11,3,11,4,4,11,12,4,12,5,5,12,13,5,13,6,6,13,7,6,7,0];return{positions:new Float32Array(p),indices:new Uint32Array(h)}}var Io=.8192,Po=.12,Bo=.05,No=.08,Do=.35;function Uo(e,n){let i=Math.floor(e.length/3),o=new Int32Array(i),t=new Map;for(let a=0;a<i;a++){let r=e[a*3],s=e[a*3+1],c=e[a*3+2],f=Math.floor(r/n),l=Math.floor(s/n),p=Math.floor(c/n),h=-1;e:for(let g=-1;g<=1;g++)for(let u=-1;u<=1;u++)for(let w=-1;w<=1;w++){let y=t.get(`${f+g},${l+u},${p+w}`);if(y)for(let k=0;k<y.length;k++){let b=y[k],T=e[b*3]-r,m=e[b*3+1]-s,x=e[b*3+2]-c;if(T*T+m*m+x*x<=n*n){h=b;break e}}}if(h<0){h=a;let g=`${f},${l},${p}`;t.has(g)||t.set(g,[]),t.get(g).push(a)}o[a]=h}return o}function Oo(e,n,i,o,t){let a=n.length;if(!a)return n;let r=new Int32Array(a),s=new Int32Array(a),c=new Float32Array(a),f=new Float32Array(a),l=new Float32Array(a),p=new Float32Array(a);for(let S=0;S<a;S++){let C=n[S].origA,z=n[S].origB;r[S]=i[C],s[S]=i[z];let O=e[C*3],J=e[C*3+1],N=e[C*3+2],H=e[z*3],Y=e[z*3+1],W=e[z*3+2],X=H-O,L=Y-J,V=W-N,G=Math.hypot(X,L,V);c[S]=G,G>1e-8&&(f[S]=X/G,l[S]=L/G,p[S]=V/G)}let h=new Map,g=(S,C)=>{h.has(S)||h.set(S,[]),h.get(S).push(C)};for(let S=0;S<a;S++)g(r[S],S),g(s[S],S);let u=new Array(a).fill(!1),w=(S,C,z)=>{let O=S,J=C,N,H,Y;for(r[O]===J?(N=-f[O],H=-l[O],Y=-p[O]):(N=f[O],H=l[O],Y=p[O]);;){let W=h.get(J);if(!W)break;let X=-1,L=Io;for(let G of W){if(u[G]||G===O)continue;let ce,me,Ce;if(r[G]===J)ce=f[G],me=l[G],Ce=p[G];else if(s[G]===J)ce=-f[G],me=-l[G],Ce=-p[G];else continue;let _e=N*ce+H*me+Y*Ce;_e>=L&&(L=_e,X=G)}if(X<0)break;u[X]=!0,z.push(X);let V=r[X]===J?s[X]:r[X];r[X]===J?(N=f[X],H=l[X],Y=p[X]):(N=-f[X],H=-l[X],Y=-p[X]),O=X,J=V}},y=[];for(let S=0;S<a;S++){if(u[S])continue;let C=[];u[S]=!0,C.push(S),w(S,s[S],C),C.reverse(),w(S,r[S],C);let z=0;for(let O of C)z+=c[O];y.push({segs:C,length:z})}let k=t>.001?t:o,b=Math.max(Math.max(o*Po,k*Bo),1.5),T=Math.max(o*Do,b),m=Math.max(o*No,1),x=1/0,I=1/0,A=1/0,$=-1/0,R=-1/0,D=-1/0;for(let S=0;S<e.length/3;S++){let C=e[S*3],z=e[S*3+1],O=e[S*3+2];C<x&&(x=C),C>$&&($=C),z<I&&(I=z),z>R&&(R=z),O<A&&(A=O),O>D&&(D=O)}let q=S=>{let C=e[S*3],z=e[S*3+1],O=e[S*3+2];return C<=x+m||C>=$-m||z<=I+m||z>=R-m||O<=A+m||O>=D-m},j=[];for(let S of y)if(!(S.length<b)){if(S.length<T){let C=S.segs[0],z=S.segs[S.segs.length-1];if(![n[C].origA,n[C].origB,n[z].origA,n[z].origB].some(q))continue}for(let C of S.segs)j.push(n[C])}return j}function zo(e,n,i){let o=Math.floor(e.length/3),t=Math.floor(n.length/3);if(o<3||t<1)return null;let a=Math.max(hn(e),1e-6),r=i>.001?i:a,s=Math.min(.6,Math.max(.25,a*.002)),c=s*.25,f=Math.max(a*1e-5,1e-4),l=Uo(e,f),p=new Float32Array(t*3),h=new Map;for(let b=0;b<t;b++){let T=n[b*3]|0,m=n[b*3+1]|0,x=n[b*3+2]|0;if(T<0||m<0||x<0||T>=o||m>=o||x>=o)continue;let I=e[T*3],A=e[T*3+1],$=e[T*3+2],R=e[m*3],D=e[m*3+1],q=e[m*3+2],j=e[x*3],S=e[x*3+1],C=e[x*3+2],z=(D-A)*(C-$)-(q-$)*(S-A),O=(q-$)*(j-I)-(R-I)*(C-$),J=(R-I)*(S-A)-(D-A)*(j-I),N=Math.hypot(z,O,J);N>1e-12&&(z/=N,O/=N,J/=N),p[b*3]=z,p[b*3+1]=O,p[b*3+2]=J;let H=(Y,W,X,L)=>{if(Y===W)return;let V=Y<W?Y:W,G=Y<W?W:Y,ce=`${V},${G}`,me=h.get(ce);me?me.face1<0&&(me.face1=b):h.set(ce,{face0:b,face1:-1,origA:Y<W?X:L,origB:Y<W?L:X})};H(l[T],l[m],T,m),H(l[m],l[x],m,x),H(l[x],l[T],x,T)}let g=[];for(let b of h.values()){if(b.face0<0)continue;if(b.face1<0){g.push(b);continue}let T=p[b.face0*3]*p[b.face1*3]+p[b.face0*3+1]*p[b.face1*3+1]+p[b.face0*3+2]*p[b.face1*3+2];Math.abs(T)<.5&&g.push(b)}let u=Oo(e,g,l,a,r);if(!u.length)return null;let w=[],y=[],k=[];for(let b of u)for(let T of[b.face0,b.face1]){if(T<0)continue;let m=p[T*3],x=p[T*3+1],I=p[T*3+2],A=e[b.origA*3],$=e[b.origA*3+1],R=e[b.origA*3+2],D=e[b.origB*3],q=e[b.origB*3+1],j=e[b.origB*3+2],S=D-A,C=q-$,z=j-R,O=Math.hypot(S,C,z);if(O<1e-8)continue;S/=O,C/=O,z/=O;let J=x*z-I*C,N=I*S-m*z,H=m*C-x*S,Y=Math.hypot(J,N,H);if(Y<1e-8)continue;J=J/Y*s,N=N/Y*s,H=H/Y*s;let W=m*c,X=x*c,L=I*c,V=w.length/3,G=[[A-J+W,$-N+X,R-H+L],[A+J+W,$+N+X,R+H+L],[D+J+W,q+N+X,j+H+L],[D-J+W,q-N+X,j-H+L]];for(let ce of G)w.push(ce[0],ce[1],ce[2]),y.push(m,x,I);k.push(V,V+1,V+2,V,V+2,V+3)}return k.length<6?null:{positions:new Float32Array(w),normals:new Float32Array(y),indices:new Uint32Array(k)}}function Ho(e,n,{dynamic:i=!1}={}){let o=Me(n.positions),t=uo(n.parents),a=Math.floor(o.length/3),r=[];for(let m=0;m<a&&m<t.length;m++){let x=t[m];x>=0&&x<a&&x!==m&&r.push(m,x)}let s=0;for(let m=0;m<a;m++)s=Math.max(s,Math.abs(o[m*3]),Math.abs(o[m*3+1]),Math.abs(o[m*3+2]));let c=Math.max(.25,s*.15),f=[],l=a;for(let m=0;m<a;m++){let x=m<t.length?t[m]:-1;if(x>=0&&x<a&&x!==m)continue;let I=o[m*3],A=o[m*3+1],$=o[m*3+2];f.push(I+c,A,$),r.push(m,l++),f.push(I,A+c,$),r.push(m,l++),f.push(I,A,$+c),r.push(m,l++)}let p=a+f.length/3,h=new Float32Array(p*3);h.set(o),f.length&&h.set(f,a*3);let g=new Float32Array(p*3);for(let m=0;m<p;m++)g[m*3+2]=1;let u=new Uint32Array(r),w=e.createVertexArray();e.bindVertexArray(w);let y=ye(e,e.ARRAY_BUFFER,h,i?e.DYNAMIC_DRAW:e.STATIC_DRAW);e.enableVertexAttribArray(0),e.vertexAttribPointer(0,3,e.FLOAT,!1,0,0);let k=ye(e,e.ARRAY_BUFFER,g);e.enableVertexAttribArray(1),e.vertexAttribPointer(1,3,e.FLOAT,!1,0,0);let b=ye(e,e.ARRAY_BUFFER,new Float32Array(p*2));e.enableVertexAttribArray(2),e.vertexAttribPointer(2,2,e.FLOAT,!1,0,0);let T=ye(e,e.ELEMENT_ARRAY_BUFFER,u);return e.bindVertexArray(null),{vao:w,positions:y,normals:k,uvs:b,lines:T,lineCount:u.length,count:a}}function Wo(e){let n=new Uint32Array(e.length*2),i=0;for(let o=0;o+2<e.length;o+=3){let t=e[o],a=e[o+1],r=e[o+2];n[i++]=t,n[i++]=a,n[i++]=a,n[i++]=r,n[i++]=r,n[i++]=t}return n}function ye(e,n,i,o=e.STATIC_DRAW){let t=e.createBuffer();return e.bindBuffer(n,t),e.bufferData(n,i,o),t}function qo(e,n,i){let o=new Image;o.onload=()=>{let t=e.createTexture();e.bindTexture(e.TEXTURE_2D,t),e.pixelStorei(e.UNPACK_FLIP_Y_WEBGL,0),e.texImage2D(e.TEXTURE_2D,0,e.RGBA,e.RGBA,e.UNSIGNED_BYTE,o),e.texParameteri(e.TEXTURE_2D,e.TEXTURE_MIN_FILTER,e.LINEAR_MIPMAP_LINEAR),e.texParameteri(e.TEXTURE_2D,e.TEXTURE_MAG_FILTER,e.LINEAR),e.texParameteri(e.TEXTURE_2D,e.TEXTURE_WRAP_S,e.REPEAT),e.texParameteri(e.TEXTURE_2D,e.TEXTURE_WRAP_T,e.REPEAT),e.generateMipmap(e.TEXTURE_2D),n.tex=t,n.ready=!0,i()},o.src=n.url}function Vo(e,n,i){let o=e.createProgram(),t=_i(e,e.VERTEX_SHADER,n),a=_i(e,e.FRAGMENT_SHADER,i);return e.attachShader(o,t),e.attachShader(o,a),e.linkProgram(o),e.deleteShader(t),e.deleteShader(a),o}function _i(e,n,i){let o=e.createShader(n);return e.shaderSource(o,i),e.compileShader(o),o}Wn();window._t=(e,...n)=>Oe.t(e,...n);window.translator=Oe;window.app={realData:{managerSettings:{}}};var ze=e=>window.chrome?.webview?.postMessage(e),Pt=null,le=null,bn=0,Ae=null,Re=null,et=!1,Ke=null,Se=null,Xe=null,Ge=!1,wt=!1,Bt=!1,tt=null;function Nt(e,n){let i=document.getElementById("preview-popout-toast");!i||!n||(i.textContent=n,i.className=`logs-popout-toast ${e||"info"}`,i.hidden=!1,requestAnimationFrame(()=>i.classList.add("visible")),clearTimeout(Nt._timer),Nt._timer=setTimeout(()=>{i.classList.remove("visible"),setTimeout(()=>{i.hidden=!0},200)},3200))}function gn(e=window._t("bundle_preview_unsaved_confirm")){return window.appConfirm({title:window._t("bundle_preview_unsaved"),message:e,okText:window._t("bundle_preview_discard"),cancelText:window._t("cancel"),danger:!0})}async function $i(e){let n=await fetch(`https://f76manager.app/locales/${e}.json`);if(!n.ok)throw new Error(`HTTP ${n.status}`);return n.json()}async function Go(){try{Oe.loadedLanguages["en-US"]=await $i("en-US"),Oe.currentLanguage="en-US";let e=new URLSearchParams(window.location.search||"").get("lang")||"";if((!e||e==="auto")&&(e=Oe.detectLanguage()||"en-US"),e!=="en-US")try{Oe.loadedLanguages[e]=await $i(e),Oe.currentLanguage=e}catch(n){console.warn("[PREVIEW-POPOUT] selected locale load failed, using en-US",n)}}catch(e){console.warn("[PREVIEW-POPOUT] locale load failed",e)}}function Ko(e){let n=(e.themeId||"").trim()||"fallout",i=typeof e.css=="string"?e.css:"";typeof e.uiAnimations=="boolean"&&document.body.classList.toggle("no-animations",e.uiAnimations===!1),Pt&&Pt!==n&&document.getElementById(`user-theme-${Pt}`)?.remove(),document.documentElement.dataset.theme=n,Pt=n;let o=`user-theme-${n}`,t=document.getElementById(o);i?(t||(t=document.createElement("style"),t.id=o),document.head.appendChild(t),t.textContent=i):t&&t.remove()}function Si(e,n){let i=window.app.realData.managerSettings;e!=null&&(i.configEditorFontSize=e),n!=null&&(i.configEditorFontFamily=n)}function Ai(){Se!=null&&(cancelAnimationFrame(Se),Se=null),Xe&&(Xe.abort(),Xe=null)}function Xo(){Ae?.destroy(),Ae=null,Re?.dispose(),Re=null,Ai(),Ke&&(Ke.abort(),Ke=null)}function nt(e){Xo();let n=document.getElementById("preview-popout-root");if(n.innerHTML=`<div class="preview-popout">${e}</div>`,window.lucide)try{window.lucide.createIcons({nodes:[n]})}catch{}return n}function vn(e){return`
        <div class="ba2-preview-header">
            <div class="ba2-preview-name">${v(le?.name||"")}</div>
            ${e?`<div class="ba2-preview-meta">${v(e)}</div>`:""}
        </div>`}function _n(e){Re?.dispose?.(),Re=null;let n={previewPath:le?.name,_meshModelVisible:Ge,_meshModelLoading:wt},i=nt(Qe.renderMeshPreview(n,e)),o=i.querySelector("#ba2-mesh-stage"),t=e.mesh;if(o&&t){let s=t.bones&&Array.isArray(t.bones.names)?t.bones.names.length:0,c=!!t.animation&&s>0,f=t;c&&(f=Ge&&Array.isArray(t.shapes)&&t.shapes.length>0?{...t,bones:null}:{...t,shapes:[],textures:[],vertexCount:0,triangleCount:0}),Re=gi(o,f)}let a=i.querySelector("#btn-mesh-wire");a&&(a.classList.toggle("ba2-preview-mesh-tool--on",et),et&&Re?.setWireframe(!0),a.onclick=()=>{et=!et,a.classList.toggle("ba2-preview-mesh-tool--on",et),Re?.setWireframe(et)});let r=i.querySelector("#btn-mesh-model");if(r&&(r.onclick=()=>{if(wt)return;let s=Array.isArray(tt?.mesh?.shapes)&&tt.mesh.shapes.length>0;if(Ge&&s){Ge=!1,_n(tt);return}if(s){Ge=!0,_n(tt);return}wt=!0,r.disabled=!0,r.textContent=window._t("preview_hkx_model_loading"),Dt({model:!0,quiet:!0})}),i.querySelector("#btn-mesh-reset")?.addEventListener("click",()=>Re?.reset()),Jo(i,Re),window.lucide)try{window.lucide.createIcons({nodes:[i]})}catch{}}function Dt({model:e=!1,quiet:n=!1}={}){if(!le)return;bn+=1,Bt=!!e,n||(Ge=!1,wt=!1,tt=null,nt(`${vn("")}<div class="ba2-preview-empty">${v(window._t("preview_loading"))}</div>`));let i={type:"BUNDLE_PREVIEW_FILE",source:le.source,mode:le.mode,path:le.path,requestId:bn};Bt&&(i.model=!0),ze(i)}var ue={previewSwfTab:"pictures",previewSwfScriptIndex:0,previewSwfImageZoom:null,previewPath:"",previewResult:null};function Yo(e){e.querySelectorAll("[data-swf-tab]").forEach(o=>{o.onclick=()=>{ue.previewSwfTab=o.dataset.swfTab||"pictures",ue.previewSwfImageZoom=null,ht(ue.previewResult)}}),e.querySelectorAll("[data-swf-image]").forEach(o=>{o.onclick=()=>{let t=o.dataset.swfImage;ue.previewSwfImageZoom=t==="stage"?"stage":Number(t),ht(ue.previewResult)}});let n=e.querySelector("#btn-preview-swf-back");n&&(n.onclick=()=>{ue.previewSwfImageZoom=null,ht(ue.previewResult)});let i=e.querySelector("#ba2-swf-script-select");i&&(i.onchange=()=>{ue.previewSwfScriptIndex=Number(i.value)||0,ht(ue.previewResult)})}function jo(e,n){Ai();let i=n?.swf||{},o=Array.isArray(i.stageFrames)?i.stageFrames.filter(Boolean):[],t=e.querySelector("#ba2-swf-stage-img"),a=e.querySelector("#ba2-mesh-anim");if(!t||!a||o.length<2||ue.previewSwfImageZoom!=="stage")return;let r=Math.max(1,Number(i.fps)||12),s=o.length/r,c=e.querySelector("#ba2-mesh-anim-play"),f=e.querySelector("#ba2-mesh-anim-icon-play"),l=e.querySelector("#ba2-mesh-anim-icon-pause"),p=e.querySelector("#ba2-mesh-anim-seek"),h=e.querySelector("#ba2-mesh-anim-time"),g=e.querySelector("#ba2-mesh-anim-loop"),u=0,w=!0,y=!0,k=performance.now(),b=0,T=$=>{let R=Math.max(0,Math.floor($||0));return`${Math.floor(R/60)}:${String(R%60).padStart(2,"0")}`},m=()=>{let $=o[u];$&&t.getAttribute("src")!==$&&(t.src=$);let R=u/r,D=s>0?Math.min(100,Math.max(0,R/s*100)):0;p&&(p.value=String(Math.round(D*10)),p.style.setProperty("--value",`${D}%`)),h&&(h.textContent=`${T(R)} / ${T(s)}`)},x=()=>{if(f&&(f.hidden=w),l&&(l.hidden=!w),c){let $=window._t(w?"preview_audio_pause":"preview_audio_play");c.title=window._t("preview_shortcut_space",$),c.setAttribute("aria-label",$)}},I=()=>{if(Se!=null)return;k=performance.now();let $=()=>{if(!w){Se=null;return}let R=performance.now();b+=R-k,k=R;let D=1e3/r,q=!1;for(;b>=D&&(b-=D,u+=1,u>=o.length&&(y?u=0:(u=o.length-1,w=!1,x())),q=!0,!!w););q&&m(),Se=w?requestAnimationFrame($):null};Se=requestAnimationFrame($)},A=()=>{w=!w,x(),w?(b=0,I()):Se!=null&&(cancelAnimationFrame(Se),Se=null)};c&&(c.onclick=()=>A()),g&&(g.onclick=()=>{y=!y,g.classList.toggle("ba2-audio-icon-btn--on",y),g.setAttribute("aria-pressed",y?"true":"false")}),p&&(p.oninput=()=>{let $=Number(p.value)/1e3;u=Math.min(o.length-1,Math.max(0,Math.floor($*o.length))),b=0,m()}),Xe&&Xe.abort(),Xe=new AbortController,document.addEventListener("keydown",$=>{if($.code!=="Space"||$.ctrlKey||$.metaKey||$.altKey||$.shiftKey)return;let R=$.target;R&&typeof R.closest=="function"&&R.closest("input, textarea, select, [contenteditable], button")||e.querySelector("#ba2-mesh-anim")&&($.preventDefault(),A())},{signal:Xe.signal}),m(),x(),I()}function ht(e){ue.previewResult=e,ue.previewPath=le?.path||le?.name||"";let n=Qe.renderSwfPreview(ue,e),i=nt(n);Yo(i),jo(i,e)}function Zo(e){if(e.kind==="text"){let o=nt(Mt({idPrefix:"popout-text-font",name:le.name,meta:Qe.formatBa2Size(e.size),text:e.text,truncated:e.truncated,showPopout:!1}));Ae=jn(o,{idPrefix:"popout-text-font",target:le,post:ze,confirm:t=>gn(t),onDirtyChange:t=>ze({type:"PREVIEW_POPOUT_DIRTY",dirty:t}),onStatus:Nt});return}if(e.kind==="mesh"){tt=e,Bt&&(wt=!1,Bt=!1,Ge=Array.isArray(e.mesh?.shapes)&&e.mesh.shapes.length>0),_n(e);return}if(e.kind==="image"&&e.dataUrl){let o=[];e.width&&e.height&&o.push(`${e.width}\xD7${e.height}`),e.format&&o.push(e.format),e.size&&o.push(Qe.formatBa2Size(e.size)),nt(`${vn(o.join(" \xB7 "))}<div class="ba2-preview-stage"><img alt="" src="${E(e.dataUrl)}"></div>`);return}if(e.kind==="swf"){ue.previewSwfTab="pictures",ue.previewSwfScriptIndex=0,ue.previewSwfImageZoom=null,ht(e);return}let n=e.kind==="none"?Qe.previewNoneMessage(e.error):window._t("bundle_preview_popout_only_main"),i=e.format?e.format:"";nt(`${vn(i)}<div class="ba2-preview-empty">${v(n)}</div>`)}function Jo(e,n){if(!n?.hasAnimation||!e)return;let i=e.querySelector("#ba2-mesh-anim-play"),o=e.querySelector("#ba2-mesh-anim-icon-play"),t=e.querySelector("#ba2-mesh-anim-icon-pause"),a=e.querySelector("#ba2-mesh-anim-seek"),r=e.querySelector("#ba2-mesh-anim-time"),s=e.querySelector("#ba2-mesh-anim-loop"),c=n.getDuration(),f=u=>{let w=Math.max(0,Math.floor(u||0));return`${Math.floor(w/60)}:${String(w%60).padStart(2,"0")}`},l=()=>{let u=n.isPlaying();if(o&&(o.hidden=u),t&&(t.hidden=!u),i){let w=window._t(u?"preview_audio_pause":"preview_audio_play");i.title=window._t("preview_shortcut_space",w),i.setAttribute("aria-label",w)}},p=()=>{let u=n.getTime(),w=c>0?Math.min(100,Math.max(0,u/c*100)):0;a&&(a.value=String(Math.round(w*10)),a.style.setProperty("--value",`${w}%`)),r&&(r.textContent=`${f(u)} / ${f(c)}`)},h=0,g=()=>{if(h)return;let u=()=>{p(),h=n.isPlaying()?requestAnimationFrame(u):0};h=requestAnimationFrame(u)};i&&(i.onclick=()=>{n.toggle(),l(),n.isPlaying()&&g()}),s&&(s.onclick=()=>{let u=!n.isLooping();n.setLoop(u),s.classList.toggle("ba2-audio-icon-btn--on",u),s.setAttribute("aria-pressed",u?"true":"false")}),a&&(a.oninput=()=>{n.seek(Number(a.value)/1e3*c),p()}),Ke&&Ke.abort(),Ke=new AbortController,document.addEventListener("keydown",u=>{if(u.code!=="Space"||u.ctrlKey||u.metaKey||u.altKey||u.shiftKey)return;let w=u.target;w&&typeof w.closest=="function"&&w.closest("input, textarea, select, [contenteditable], button")||e.querySelector("#ba2-mesh-anim")&&(u.preventDefault(),n.toggle(),l(),n.isPlaying()&&g())},{signal:Ke.signal}),l(),p(),n.isPlaying()&&g()}async function Qo(e){if(Ae?.isDirty()){if(!await gn())return;ze({type:"PREVIEW_POPOUT_DIRTY",dirty:!1})}Si(e.fontSize,e.fontFamily),le=e.target,document.title=`F76 Manager \u2014 ${le?.name||""}`,Dt()}function ea(e){let n=Ae?.handleMessage(e);if(e.type!=="BUNDLE_TEXT_EDIT_SAVED"||!le||!(String(e.path||"").toLowerCase()===String(le.entryPath||"").replace(/\\/g,"/").replace(/^\/+/,"").toLowerCase())||e.archive!==le.archive)return;let o=Math.max(e.source.lastIndexOf("\\"),e.source.lastIndexOf("/"));le={...le,source:e.source.slice(0,o),mode:"folder",path:e.source.slice(o+1)},n?(ze({type:"PREVIEW_POPOUT_DIRTY",dirty:!1}),Nt("success",window._t("bundle_preview_saved",le.name))):Ae?.isDirty()||Dt()}async function ta(){if(Ae?.isDirty()){if(!await gn())return;ze({type:"PREVIEW_POPOUT_DIRTY",dirty:!1})}ze({type:"PREVIEW_POPOUT_CLOSE_CONFIRMED"})}async function ki(){await Go(),window.chrome?.webview?.addEventListener("message",e=>{let n=e.data;if(!(!n||typeof n!="object"))switch(n.type){case"THEME_SYNC":Ko(n);break;case"PREVIEW_POPOUT_SHOW":Qo(n);break;case"PREVIEW_POPOUT_CLOSE_REQUEST":ta();break;case"BUNDLE_FILE_PREVIEW":Number(n.requestId)===bn&&Zo(n);break;case"BUNDLE_PREVIEW_SOURCE_CHANGED":if(!le||Ae?.isDirty()||String(le.mode||"").toLowerCase()!=="folder")break;{let i=String(n.path||"").replace(/\\/g,"/").replace(/^\/+/,"").toLowerCase(),o=String(le.path||"").replace(/\\/g,"/").replace(/^\/+/,"").toLowerCase();i&&i===o&&Dt()}break;case"BUNDLE_TEXT_EDIT_CONTENT":Ae?.handleMessage(n);break;case"BUNDLE_TEXT_EDIT_SAVED":case"BUNDLE_TEXT_EDIT_SAVE_FAILED":ea(n);break;case"CONFIG_EDITOR_FONT_CHANGED":Si(n.fontSize,n.fontFamily),Ae?.applyFont({size:n.fontSize,family:n.fontFamily});break}}),ze({type:"PREVIEW_POPOUT_READY"})}document.readyState==="loading"?document.addEventListener("DOMContentLoaded",ki):ki();})();

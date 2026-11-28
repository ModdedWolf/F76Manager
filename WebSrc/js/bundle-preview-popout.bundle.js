(()=>{var qt=class{constructor(){this.currentLanguage="en-US",this.loadedLanguages={},this.fallbackLanguage="en-US",this.pendingRequests={}}async init(){try{await this.loadLanguage(this.fallbackLanguage)}catch(o){console.error("[Translator] Critical: Failed to load fallback language.",o)}let t=typeof window.__F76_BOOT_LANGUAGE=="string"?window.__F76_BOOT_LANGUAGE:"",i=t&&t!=="auto"?t:this.detectLanguage();if(i!==this.fallbackLanguage)try{await this.loadLanguage(i),this.currentLanguage=i}catch(o){console.warn("[Translator] Failed to load detected language, sticking to fallback.",o)}this.applyDocumentLanguage()}applyDocumentLanguage(){if(typeof document>"u"||!document.documentElement)return;let t=String(this.currentLanguage||this.fallbackLanguage);document.documentElement.lang=t==="template-LANG"?this.fallbackLanguage:t}async setLanguage(t){if(t&&(t==="auto"&&(t=this.detectLanguage()),!(this.currentLanguage===t&&this.loadedLanguages[t]))){console.log(`[Translator] Switching to ${t}...`);try{await this.loadLanguage(t),this.currentLanguage=t,console.log(`[Translator] Language set to ${t}`)}catch{console.error(`[Translator] Failed to load ${t}, falling back to ${this.fallbackLanguage}`),this.currentLanguage=this.fallbackLanguage}this.applyDocumentLanguage()}}loadLanguage(t){return this.loadedLanguages[t]?Promise.resolve(this.loadedLanguages[t]):new Promise((i,o)=>{if(this.pendingRequests[t]={resolve:i,reject:o},window.chrome&&window.chrome.webview){console.log(`[Translator] Requesting ${t} from backend...`);let n=0,a=10;window.chrome.webview.postMessage({type:"LOAD_LANGUAGE",lang:t});let r=setInterval(()=>{if(!this.pendingRequests[t]){clearInterval(r);return}n++,n>=a?(clearInterval(r),this.pendingRequests[t]&&(console.warn(`[Translator] Timeout loading ${t} after ${a} attempts`),delete this.pendingRequests[t],o(new Error("Timeout")))):(console.log(`[Translator] Retry ${n}/${a} for ${t}...`),window.chrome.webview.postMessage({type:"LOAD_LANGUAGE",lang:t}))},500)}else console.warn("[Translator] No backend detected, trying fetch fallback..."),fetch(`locales/${t}.json`).then(n=>n.json()).then(n=>{this.loadedLanguages[t]=n,delete this.pendingRequests[t],i(n)}).catch(o)})}receiveLanguageContent(t,i,o){let n=this.pendingRequests[t];n&&(o?(console.error(`[Translator] Backend reported error for ${t}:`,o),n.reject(new Error(o))):(this.loadedLanguages[t]=i,n.resolve(i)),delete this.pendingRequests[t])}detectLanguage(){let t=navigator.language||navigator.userLanguage||"en-US";return t.startsWith("en")?"en-US":t.startsWith("ja")?"ja-JP":t.startsWith("fr")?"fr-FR":t.startsWith("de")?"de-DE":t.startsWith("es")?"es-ES":t.startsWith("it")?"it-IT":t.startsWith("pl")?"pl-PL":t.startsWith("ru")?"ru-RU":t.startsWith("pt")?"pt-BR":t.startsWith("zh")?t.toLowerCase().includes("tw")||t.toLowerCase().includes("hk")?"zh-TW":"zh-CN":t.startsWith("ko")?"ko-KR":"en-US"}t(t,...i){let o=null;return this.loadedLanguages[this.currentLanguage]&&(o=this.loadedLanguages[this.currentLanguage][t]),!o&&this.loadedLanguages[this.fallbackLanguage]&&(o=this.loadedLanguages[this.fallbackLanguage][t]),o||(o=t),i.length>0&&i.forEach((n,a)=>{o=o.split(`{${a}}`).join(String(n))}),o}},Ie=new qt;var ot=null,gt=null;function at(e){return String(e??"").replace(/&/g,"&amp;").replace(/</g,"&lt;").replace(/>/g,"&gt;").replace(/"/g,"&quot;")}function Bi(e){let t=String(e??""),i=/["'«「]([^"'»」]+)["'»」]/g,o=0,n,a=[];for(;(n=i.exec(t))!==null;)n.index>o&&a.push(at(t.slice(o,n.index))),a.push(`<code>${at(n[1])}</code>`),o=n.index+n[0].length;return o<t.length&&a.push(at(t.slice(o))),a.join("").replace(/\n/g,"<br>")}function Ii(e){return!Array.isArray(e)||e.length===0?[]:e.map(t=>{if(t==null)return null;if(typeof t=="string"||typeof t=="number"){let o=String(t);return{value:o,label:o}}let i=String(t.value??t.id??t.key??"");return i?{value:i,label:String(t.label??t.name??i)}:null}).filter(Boolean)}function Cn(e=!1){let t=ot,i=gt;ot=null,gt=null;try{i?.()}catch{}let o=document.getElementById("confirm-modal");o&&o.classList.remove("active","confirm-modal--compact");let n=document.getElementById("confirm-alt");n&&(n.hidden=!0);let a=document.getElementById("confirm-prompt-clear");a&&(a.hidden=!0);let r=document.getElementById("confirm-prompt-select");if(r&&(r.hidden=!0,r.innerHTML=""),t)try{t(e)}catch{}}function Pn(e={}){return new Promise(t=>{let i=document.getElementById("confirm-modal"),o=document.getElementById("confirm-title"),n=document.getElementById("confirm-message"),a=document.getElementById("confirm-icon"),r=document.getElementById("confirm-ok"),s=document.getElementById("confirm-cancel"),c=document.getElementById("confirm-alt"),m=document.getElementById("confirm-close-top"),l=document.getElementById("confirm-prompt-wrap"),p=document.getElementById("confirm-prompt-input"),w=document.getElementById("confirm-prompt-clear"),y=document.getElementById("confirm-prompt-label"),u=document.getElementById("confirm-prompt-select"),h=l?.querySelector(".confirm-prompt-field");if(!i||!o||!n||!r||!s){console.warn("[appConfirm] #confirm-modal elements missing"),t(!1);return}Cn(!1);let $=window._t,k=!!e.danger,b=Ii(e.choices),S=b.length>0,f=!!e.prompt||S;i.classList.toggle("confirm-modal--compact",!!e.compact),o.textContent=e.title??"Confirmation",n.innerHTML=Bi(e.message??""),n.style.whiteSpace="normal",n.hidden=f&&!e.message;let g=()=>{w&&(w.hidden=!f||S||!p?.value)};if(l&&p){if(f)if(l.hidden=!1,y&&(y.textContent=e.promptLabel||"",y.hidden=!e.promptLabel,y.setAttribute("for",S?"confirm-prompt-select":"confirm-prompt-input")),S&&u){h&&(h.hidden=!0),p.value="",u.hidden=!1,u.innerHTML=b.map(z=>`<option value="${at(z.value)}">${at(z.label)}</option>`).join("");let B=e.defaultValue!=null?String(e.defaultValue):b[0].value;u.value=b.some(z=>z.value===B)?B:b[0].value}else h&&(h.hidden=!1),u&&(u.hidden=!0,u.innerHTML=""),p.value=e.defaultValue??"",p.placeholder=e.placeholder??"",p.maxLength=e.maxLength||120;else l.hidden=!0,p.value="",h&&(h.hidden=!1),u&&(u.hidden=!0,u.innerHTML="");g()}r.textContent=e.okText??e.confirmLabel??"OK",s.textContent=e.cancelText??e.cancelLabel??(typeof $=="function"?$("cancel"):"Cancel"),m&&m.setAttribute("aria-label",s.textContent);let R=!!(c&&e.altText&&!f);c&&(c.hidden=!R,c.textContent=R?e.altText:""),a&&a.setAttribute("data-lucide",k?"trash-2":f?"pencil":"help-circle");let A=document.activeElement,x=()=>{r.removeEventListener("click",N),s.removeEventListener("click",X),c&&c.removeEventListener("click",ne),m&&m.removeEventListener("click",X),i.removeEventListener("click",L),document.removeEventListener("keydown",P),p&&(p.removeEventListener("keydown",U),p.removeEventListener("input",D)),w&&w.removeEventListener("click",Y)},F=B=>{if(ot===t){ot=null,gt=null,i.classList.remove("active","confirm-modal--compact"),l&&(l.hidden=!0),h&&(h.hidden=!1),u&&(u.hidden=!0,u.innerHTML=""),n&&(n.hidden=!1),c&&(c.hidden=!0),w&&(w.hidden=!0),x(),t(B);try{A&&typeof A.focus=="function"&&A.focus()}catch{}}},N=()=>{if(f){if(S){let z=(u?.value??"").trim();if(!z){try{u?.focus()}catch{}return}F(z);return}let B=(p?.value??"").trim();if(!B){try{p?.focus()}catch{}return}F(B);return}F(!0)},X=()=>F(f?null:!1),ne=()=>F("alt"),L=B=>{B.target===i&&F(f?null:!1)},P=B=>{B.key==="Escape"&&(B.preventDefault(),F(f?null:!1))},U=B=>{B.key==="Enter"&&(B.preventDefault(),N())},D=()=>g(),Y=B=>{if(B.preventDefault(),!!p){p.value="",g();try{p.focus()}catch{}}};if(ot=t,gt=x,r.addEventListener("click",N),s.addEventListener("click",X),R&&c.addEventListener("click",ne),m&&m.addEventListener("click",X),i.addEventListener("click",L),document.addEventListener("keydown",P),f&&!S&&p&&(p.addEventListener("keydown",U),p.addEventListener("input",D)),f&&w&&w.addEventListener("click",Y),i.classList.add("active"),window.lucide)try{a&&a.parentElement?.querySelectorAll("svg").forEach(B=>B.remove()),window.lucide.createIcons({nodes:[i]})}catch{}try{f&&S&&u?u.focus():f&&p?(p.focus(),p.select()):r.focus()}catch{}})}function Ni(e={}){return Pn({...e,prompt:!0,title:e.title??(typeof window._t=="function"?window._t("new_preset"):"Name"),message:e.message??"",okText:e.okText??(typeof window._t=="function"&&window._t("ok")||"OK"),cancelText:e.cancelText??(typeof window._t=="function"?window._t("cancel"):"Cancel")})}function Bn(){window.appConfirm=Pn,window.appPrompt=Ni,window.dismissAppConfirm=()=>Cn(!1)}function v(e){return String(e??"").replace(/&/g,"&amp;").replace(/</g,"&lt;").replace(/>/g,"&gt;").replace(/"/g,"&quot;").replace(/'/g,"&#39;")}function E(e){return v(e).replace(/`/g,"&#96;")}function Kt(e){return String(e??"").replace(/\\/g,"\\\\").replace(/'/g,"\\'").replace(/\r/g,"\\r").replace(/\n/g,"\\n")}var Gt="default",st=[{id:"default",label:null,css:"'JetBrains Mono', Consolas, monospace"},{id:"consolas",label:"Consolas",css:"Consolas, monospace"},{id:"cascadia-mono",label:"Cascadia Mono",css:"'Cascadia Mono', Consolas, monospace"},{id:"cascadia-code",label:"Cascadia Code",css:"'Cascadia Code', Consolas, monospace"},{id:"courier-new",label:"Courier New",css:"'Courier New', monospace"},{id:"lucida-console",label:"Lucida Console",css:"'Lucida Console', monospace"},{id:"inter",label:"Inter",css:"'Inter', sans-serif"},{id:"roboto-condensed",label:"Roboto Condensed",css:"'Roboto Condensed', sans-serif"}];function Vt(e){let t=Math.round(Number(e));return Number.isFinite(t)?Math.min(28,Math.max(9,t)):12}function Xt(e){let t=String(e??"").trim().toLowerCase();return st.some(i=>i.id===t)?t:Gt}function In(e){if(e.label)return e.label;let t=typeof window._t=="function"?window._t("config_editor_font_default"):"";return t&&t!=="config_editor_font_default"?t:"Default (JetBrains Mono)"}function rt(e=window.app?.realData?.managerSettings){return{size:Vt(e?.configEditorFontSize??12),family:Xt(e?.configEditorFontFamily)}}function $t(e,t=rt()){if(!e)return;let i=st.find(o=>o.id===Xt(t.family))||st[0];e.style.setProperty("--cfg-editor-font-size",`${Vt(t.size)}px`),e.style.setProperty("--cfg-editor-font-family",i.css)}var xt=null;function Nn(e){let t=Vt(e.size),i=Xt(e.family),o=window.app?.realData?.managerSettings;o&&(o.configEditorFontSize=t,o.configEditorFontFamily=i),xt&&clearTimeout(xt),xt=setTimeout(()=>{xt=null,window.chrome?.webview?.postMessage({type:"SAVE_CONFIG_EDITOR_FONT",fontSize:t,fontFamily:i})},400)}var Ve=(e,t)=>{let i=typeof window._t=="function"?window._t(e):"";return i&&i!==e?i:t};function Dn(e,{idPrefix:t,getFont:i,onStep:o,onFamily:n,onReset:a,isSuspended:r=()=>!1}){if(!e)return{close(){},destroy(){}};let s=null,c=()=>{s&&(s.remove(),s=null,e.setAttribute("aria-expanded","false"),document.removeEventListener("mousedown",m,!0),document.removeEventListener("keydown",l,!0))},m=y=>{s&&(s.contains(y.target)||e.contains(y.target)||y.target?.closest?.(".themed-select-menu")||c())},l=y=>{if(y.key!=="Escape"||!s||r()||document.querySelector(".themed-select-menu"))return;let u=s.querySelector(`#${t}-hint`);if(u&&!u.hidden){y.preventDefault(),y.stopPropagation(),u.hidden=!0;let h=s.querySelector(`#${t}-info`);h?.setAttribute("aria-expanded","false"),h?.classList.remove("active");return}y.preventDefault(),y.stopPropagation(),c(),e.focus()},p=()=>{let y=i();s=document.createElement("div"),s.className="config-font-popover",s.setAttribute("role","dialog"),s.setAttribute("aria-label",Ve("config_editor_font","Editor font"));let u=Ve("config_editor_font_hint","Tip: Ctrl + Mouse Wheel in the editor changes the size. Ctrl + 0 resets it.");s.innerHTML=`
            <div class="config-font-head">
                <h3>${v(Ve("config_editor_font","Editor font"))}</h3>
                <div class="config-font-info-wrap">
                    <button type="button" class="config-font-info" id="${t}-info" aria-expanded="false" aria-controls="${t}-hint" aria-label="${E(u)}">
                        <i data-lucide="info"></i>
                    </button>
                    <div class="config-font-hint" id="${t}-hint" role="tooltip" hidden>${v(u)}</div>
                </div>
            </div>
            <span class="config-font-label">${v(Ve("config_editor_font_size_label","Font size"))}</span>
            <div class="config-font-stepper">
                <button type="button" data-font-step="-1" aria-label="-"><i data-lucide="minus"></i></button>
                <span id="${t}-size-value" class="config-font-value">${y.size}px</span>
                <button type="button" data-font-step="1" aria-label="+"><i data-lucide="plus"></i></button>
            </div>
            <label class="config-font-label" for="${t}-family">${v(Ve("config_editor_font_family_label","Font"))}</label>
            <select id="${t}-family" class="tweak-select">
                ${st.map(f=>`<option value="${E(f.id)}" ${f.id===y.family?"selected":""}>${v(In(f))}</option>`).join("")}
            </select>
            <div class="config-font-actions">
                <button type="button" class="btn-popup secondary" id="${t}-reset">${v(Ve("config_editor_font_reset","Reset"))}</button>
            </div>`,e.parentElement.appendChild(s);let h=e.getBoundingClientRect(),$=e.parentElement.getBoundingClientRect();s.style.top=`${h.bottom-$.top+6}px`,s.style.right=`${Math.max(0,$.right-h.right)}px`;try{window.lucide?.createIcons({nodes:[s]})}catch{}let k=s.querySelector(`#${t}-info`),b=s.querySelector(`#${t}-hint`),S=f=>{!b||!k||(b.hidden=!f,k.setAttribute("aria-expanded",String(f)),k.classList.toggle("active",f))};k?.addEventListener("click",f=>{f.stopPropagation(),S(!!b?.hidden)}),s.addEventListener("click",f=>{!b||b.hidden||f.target.closest(`#${t}-info, #${t}-hint`)||S(!1)}),s.querySelectorAll("[data-font-step]").forEach(f=>{f.addEventListener("click",()=>o(Number(f.dataset.fontStep)))}),s.querySelector(`#${t}-family`)?.addEventListener("change",f=>n(f.target.value)),s.querySelector(`#${t}-reset`)?.addEventListener("click",()=>a()),e.setAttribute("aria-expanded","true"),document.addEventListener("mousedown",m,!0),document.addEventListener("keydown",l,!0)},w=()=>{s?c():p()};return e.addEventListener("click",w),{close:c,destroy(){c(),e.removeEventListener("click",w)}}}var zn=Math.floor(Math.random()*1e9);function On(e){return e==="missing_edit"?window._t("bundle_preview_edit_missing"):e==="missing_save"?window._t("bundle_preview_save_missing"):e==="outside_workspace"?window._t("bundle_preview_edit_outside"):e?window._t("bundle_preview_edit_failed",e):""}function Et({idPrefix:e,name:t,meta:i,text:o,truncated:n,showPopout:a}){return`
        <div class="ba2-text-view" data-ba2-text-view>
            <div class="ba2-preview-header ba2-text-header">
                <div class="ba2-text-title">
                    <div class="ba2-preview-name">${v(t)}</div>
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
            ${n?`<div class="ba2-preview-note" data-text-truncated>${v(window._t("preview_truncated"))}</div>`:""}
            <div class="ba2-text-body">
                <textarea class="ba2-text-editor" data-text-edit spellcheck="false" wrap="off" readonly>${v(o||"")}</textarea>
            </div>
        </div>
    `}function Hn(e,{idPrefix:t,target:i,post:o,confirm:n,onDirtyChange:a,onStatus:r,onPopout:s,initialEdit:c=null}){let m=e?.querySelector("[data-ba2-text-view]");if(!m)return null;let l=m.querySelector("[data-text-edit]"),p=m.querySelector("[data-text-dirty]"),w=m.querySelector('[data-text-action="save"]'),y=m.querySelector('[data-text-action="discard"]'),u=m.querySelector("[data-text-truncated]"),h=!1,$=!1,k=!1,b=!1,S="",f="utf8",g="lf",R=0,A=0,x=!1,F=rt();$t(m,F);let N=()=>{p&&(p.hidden=!x),w&&(w.disabled=!k||b||$||!x),y&&(y.hidden=!x),l&&(l.readOnly=!k||b||h)},X=M=>{x!==M&&(x=M,N(),a?.(x))},ne=()=>{h||!i||k||b||(h=!0,N(),R=++zn,o({type:"BUNDLE_LOAD_TEXT_EDIT",source:i.source,mode:i.mode,path:i.path,requestId:R}))},L=()=>{!k||b||$||!x||!i||!l||($=!0,N(),A=++zn,o({type:"BUNDLE_SAVE_TEXT_EDIT",archive:i.archive,path:i.entryPath,text:l.value,encoding:f,eol:g,requestId:A}))},P=async()=>{!x||!l||n&&!await n(window._t("bundle_preview_unsaved_confirm"))||(l.value=S,X(!1))},U=M=>{let O=F;F=rt({configEditorFontSize:M.size,configEditorFontFamily:M.family}),$t(m,F),(O.size!==F.size||O.family!==F.family)&&Nn(F);let G=document.getElementById(`${t}-size-value`);G&&(G.textContent=`${F.size}px`)},D=M=>{let O=M===0?12:F.size+M;U({...F,size:O})},Y=Dn(m.querySelector(`#${t}-btn`),{idPrefix:t,getFont:()=>F,onStep:D,onFamily:M=>U({...F,family:M}),onReset:()=>U({size:12,family:Gt})}),B=M=>{M.ctrlKey&&(M.preventDefault(),M.deltaY&&D(M.deltaY<0?1:-1))},z=M=>{if(!(M.ctrlKey||M.metaKey)||M.altKey||!m.contains(document.activeElement))return;let O=M.key;if(O==="s"||O==="S"){M.preventDefault(),M.stopPropagation(),L();return}let G=null;O==="="||O==="+"?G=1:O==="-"||O==="_"?G=-1:O==="0"&&(G=0),G!==null&&(M.preventDefault(),M.stopPropagation(),D(G))},q=()=>X(l.value!==S),te=M=>{if(M.key!=="Tab"||M.ctrlKey||M.altKey||M.metaKey)return;M.preventDefault();let O=l.selectionStart,G=l.selectionEnd;l.setRangeText("	",O,G,"end"),q()},K=m.querySelector(".ba2-text-body");if(K?.addEventListener("wheel",B,{passive:!1}),document.addEventListener("keydown",z,!0),l?.addEventListener("input",q),l?.addEventListener("keydown",te),w?.addEventListener("click",L),y?.addEventListener("click",()=>{P()}),m.querySelector("[data-preview-popout]")?.addEventListener("click",()=>s?.()),c&&l){S=c.original,f=c.encoding,g=c.eol,k=!0,l.value=c.value,l.readOnly=!1,u&&(u.hidden=!0),N(),q(),l.scrollTop=c.scrollTop||0;let M=c.selectionStart??0,O=c.selectionEnd??M;try{l.setSelectionRange(M,O)}catch{}}else N(),ne();return{isDirty:()=>x,isEditing:()=>k,getEditState:()=>k&&l?{original:S,value:l.value,encoding:f,eol:g,scrollTop:l.scrollTop,selectionStart:l.selectionStart,selectionEnd:l.selectionEnd}:null,applyFont(M){F=rt({configEditorFontSize:M.size,configEditorFontFamily:M.family}),$t(m,F);let O=document.getElementById(`${t}-size-value`);O&&(O.textContent=`${F.size}px`)},handleMessage(M){if(M?.type==="BUNDLE_TEXT_EDIT_CONTENT"&&R&&M.requestId===R){if(R=0,h=!1,M.error)return M.error==="too_large"?(b=!0,u&&(u.hidden=!1,u.textContent=window._t("bundle_preview_edit_too_large")),N(),!0):(N(),r?.("error",On(M.error)),!0);if(S=M.text||"",f=M.encoding||"utf8",g=M.eol||"lf",k=!0,l){l.value=S,l.scrollTop=0;try{l.setSelectionRange(0,0)}catch{}}return u&&(u.hidden=!0),X(!1),N(),!0}return(M?.type==="BUNDLE_TEXT_EDIT_SAVED"||M?.type==="BUNDLE_TEXT_EDIT_SAVE_FAILED")&&A&&M.requestId===A?(A=0,$=!1,M.type==="BUNDLE_TEXT_EDIT_SAVE_FAILED"?(N(),r?.("error",On(M.error)),!0):(S=l.value,X(!1),N(),!0)):!1},destroy(){Y.destroy(),K?.removeEventListener("wheel",B),document.removeEventListener("keydown",z,!0)}}}function Xn(e){return e==="unsupported"?window._t("preview_unsupported_format"):e==="hkx_behavior"?window._t("preview_hkx_behavior"):e==="hkx_character"?window._t("preview_hkx_character"):e==="hkx_project"?window._t("preview_hkx_project"):e==="hkx_not_clip"?window._t("preview_hkx_not_clip"):e==="hkx_no_skeleton"?window._t("preview_hkx_no_skeleton"):e==="not_swf"||e==="swf_parse"||e==="swf_decompress"?window._t("preview_swf_failed"):window._t("preview_unavailable")}function we(e){let t=Number(e)||0;return t<1024?`${t} B`:t<1024*1024?`${(t/1024).toFixed(1)} KB`:`${(t/(1024*1024)).toFixed(1)} MB`}function Di(e,t,i,o){let n=i?e.getOverlaySourceSize(i):void 0;return n?we(n):o&&!t.size?"\u2014":we(t.size)}function Jt(e){return String(e||"").replace(/\\/g,"/").toLowerCase()}function Yn(e){let t=e.files.reduce((i,o)=>i+(o.added?0:1),0);for(let i of Object.keys(e.folders))t+=Yn(e.folders[i]);return e.totalFiles=t,t}function jn(e,t){let i=0;for(let o of e.files)o.added||t.has(Jt(o.fullPath))&&i++;for(let o of Object.keys(e.folders))i+=jn(e.folders[o],t);return i}function Yt(e,t){return e?t===0?{checked:!1,indeterminate:!1}:t===e?{checked:!0,indeterminate:!1}:{checked:!1,indeterminate:!0}:{checked:!1,indeterminate:!1}}function Ui(e){return e.getStagedBa2Sources().length===0&&e.selectedFolders.size>0&&e.selectedMods.size===0&&e.externalFiles.size===0?window._t("file_entry_folders_only"):window._t("file_entry_expand_ba2")}function zi(e,t){let i=e.normalizeArchiveKey(t),{replaced:o,added:n}=e.getOverlayCounts(i),a="";return o>0&&(a+=`<div class="staged-partial-badge staged-replaced-badge">${v(window._t("bundle_replaced_count",o))}</div>`),n>0&&(a+=`<div class="staged-partial-badge staged-replaced-badge staged-added-badge">${v(window._t("bundle_added_count",n))}</div>`),a}function Wn(e,t){let i=e.normalizeArchiveKey(t),o=zi(e,t),n=e.ba2TotalPaths.get(i);if(!n)return o;let a=e.getSelectedCount(i);return a>=n?o:`<div class="staged-partial-badge">${v(window._t("staged_partial_files",a,n))}</div>${o}`}function Qt(e){let t={folders:{},files:[]};for(let i of e){let o=String(i.path||""),n=o.split("/").filter(Boolean);if(n.length===0)continue;let a=t;for(let r=0;r<n.length-1;r++){let s=n[r];a.folders[s]||(a.folders[s]={folders:{},files:[]}),a=a.folders[s]}a.files.push({name:n[n.length-1],size:i.unpackedSize,fullPath:o,added:!!i.added})}return Yn(t),t}function en(e,t){return t?e.toLowerCase().includes(t.toLowerCase()):!0}function tn(e,t,i,o=0,n=!1){let a=i.inspectorFilter||"",r=i.inspectorExpandedDirs||new Set,s=n?"":i.getArchiveSelectionKey(),c=n?new Set:i.getSelectionForArchive(s),m=Object.keys(e.folders).sort((u,h)=>u.localeCompare(h)),l=[...e.files].sort((u,h)=>u.name.localeCompare(h.name)),p=8+o*14,w="";for(let u of m){let h=e.folders[u],$=t?`${t}/${u}`:u,k=r.has($),b="";if((k||a)&&(b=tn(h,$,i,o+1,n),!b&&a))continue;let S=h.totalFiles??0,f=jn(h,c),g=Yt(S,f),R=n?"":`
                    <input type="checkbox" class="ba2-tree-check ba2-tree-folder-check"
                        data-check-type="folder"
                        data-folder-path="${E($)}"
                        ${g.checked?"checked":""}
                        ${g.indeterminate?'data-indeterminate="true"':""}>`;w+=`
            <div class="ba2-tree-folder${k?" ba2-tree-folder--expanded":""}" data-folder-path="${E($)}">
                <div class="ba2-tree-row ba2-tree-folder-row${n?" ba2-tree-row--readonly":""}" style="padding-left: ${p}px">
                    ${R}
                    <button type="button" class="ba2-tree-folder-btn" data-folder-path="${E($)}">
                        <i data-lucide="chevron-right" class="ba2-tree-chevron"></i>
                        <i data-lucide="folder" class="ba2-tree-folder-icon"></i>
                        <span>${v(u)}</span>
                    </button>
                </div>
                ${k?`<div class="ba2-tree-children">${b}</div>`:""}
            </div>
        `}let y=!n&&i.inspectedBa2Path&&i.selectedFolders.size>0?i.getFolderOverrides():null;for(let u of l){if(!en(u.fullPath,a))continue;let h=Jt(u.fullPath),$=n?"":i.getReplacement(s,h),k=!!u.added||!!$&&i.isOverlayAddition(s,h),b=!$&&!k&&y&&y.get(h)||"",S=c.has(h)||!!$||k,f=n?"":`
                <input type="checkbox" class="ba2-tree-check ba2-tree-file-check"
                    data-check-type="file"
                    data-file-path="${E(h)}"
                    ${S?"checked":""}
                    ${$||k?"disabled":""}>`,g=!n&&i.previewPath===h,R="",A="";k&&$?(R=window._t("bundle_added_from",$),A=window._t("bundle_added_badge")):$?(R=window._t("bundle_replaced_from",$),A=window._t("bundle_replaced_badge")):b&&(R=window._t("bundle_overridden_by_folder",b),A=window._t("bundle_replaced_badge"));let x=R?`<span class="ba2-tree-replaced-badge${k?" ba2-tree-added-badge":""}" title="${E(R)}">${v(A)}</span>`:"";w+=`
            <div class="ba2-tree-row ba2-tree-file${n?" ba2-tree-row--readonly":""}${g?" ba2-tree-file--previewing":""}${R?" ba2-tree-file--replaced":""}${k?" ba2-tree-file--added":""}" data-preview-path="${E(h)}" style="padding-left: ${p}px">
                ${f}
                <i data-lucide="${Wi(u.name)}" class="ba2-tree-file-icon"></i>
                <span class="ba2-tree-file-name">${v(u.name)}</span>
                ${x}
                <span class="ba2-tree-file-size">${v(Di(i,u,$,k))}</span>
            </div>
        `}return w}function Oi(e){let t=e.inspectedBa2Path?e.normalizeArchiveKey(e.inspectedBa2Path):"",i="";for(let n of e.selectedMods){let a=e.resolveArchivePath(n),r=e.normalizeArchiveKey(a);if(t&&r===t&&e.inspectedBa2Path)continue;let s=t&&r===t?" file-entry-staged-item--active":"",c=Wn(e,a);i+=`
            <div class="file-entry-staged-item file-entry-staged-ba2 bundle-staged-item bundle-staged-item--internal staged-item staged-item-internal${s}" data-path="${E(a)}">
                <i data-lucide="package" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${v(n.split("/").pop())}</div>
                    <div class="bundle-staged-item-meta">${window._t("internal_mod")}</div>
                    ${c}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${E(n)}" data-type="internal" title="${E(window._t("remove_button"))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `}for(let n of e.externalFiles){let a=e.normalizeArchiveKey(n);if(t&&a===t&&e.inspectedBa2Path)continue;let r=t&&a===t?" file-entry-staged-item--active":"",s=Wn(e,n);i+=`
            <div class="file-entry-staged-item file-entry-staged-ba2 bundle-staged-item bundle-staged-item--external staged-item staged-item-external${r}" data-path="${E(n)}">
                <i data-lucide="file-archive" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${v(n.split(/[\\/]/).pop())}</div>
                    <div class="bundle-staged-item-meta bundle-staged-item-meta--external">${v(n)}</div>
                    ${s}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${E(n)}" data-type="external" title="${E(window._t("remove_button"))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `}let o=e.inspectedFolderPath?e.normalizeFolderKey(e.inspectedFolderPath):"";for(let n of e.selectedFolders){let a=e.normalizeFolderKey(n);if(o&&a===o&&e.inspectedFolderPath)continue;let r=o&&a===o?" file-entry-staged-item--active":"",s=e.ba2TotalPaths.get(a),c="";if(s){let m=e.getSelectedCount(a);m<s&&(c=`<div class="staged-partial-badge">${v(window._t("staged_partial_files",m,s))}</div>`)}i+=`
            <div class="file-entry-staged-item file-entry-staged-folder bundle-staged-item bundle-staged-item--folder staged-item${r}" data-path="${E(n)}">
                <i data-lucide="folder" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${v(n.split(/[\\/]/).pop()||n)}</div>
                    <div class="bundle-staged-item-meta">${window._t("staged_folder")}</div>
                    ${c}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${E(n)}" data-type="folder" title="${E(window._t("remove_button"))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `}return i}function jt(e){let t=e.getArchiveSelectionKey();if(!t)return"";let i=!!e.inspectorFilter,o=i?e.getFilteredSelectedCount(t):e.getSelectedCount(t),n=i?e.getFilteredEntryCount():e.ba2TotalPaths.get(t)||e.inspectorFileCount||0;return n?i?window._t("inspector_selected_count_filtered",o,n):window._t("inspector_selected_count",o,n):""}function Hi(e){return Zn(e,{unified:!0})}function qn(e){let t=e.inspectedFolderPath||(e.inspectedBa2Path?e.inspectedResolvedPath||e.resolveArchivePath(e.inspectedBa2Path):"");return t?`<div class="bundle-path-bar" title="${E(t)}">${v(t)}</div>`:""}function Kn(e){if(e.inspectedFolderPath){let c=E(e.inspectorFilter||""),m=jt(e);return`
        <div class="bundle-inspector-pathbar">
            <div class="search-box bundle-inspector-search-wrap">
                <i data-lucide="search"></i>
                <input type="text" id="ba2-inspector-filter" class="bundle-field" placeholder="${v(window._t("inspector_search_placeholder"))}" value="${c}">
                <button type="button" class="search-clear" id="ba2-inspector-filter-clear" title="${E(window._t("clear_search"))}" aria-label="${E(window._t("clear_search"))}" ${e.inspectorFilter?"":"hidden"}>
                    <i data-lucide="x"></i>
                </button>
            </div>
            <div class="bundle-inspector-pathbar-meta">
                <span id="ba2-inspector-count">${v(m)}</span>
            </div>
            <div class="bundle-inspector-pathbar-actions">
                <button type="button" class="bundle-text-btn" id="btn-inspector-select-all">${window._t("inspector_select_all")}</button>
                <button type="button" class="bundle-text-btn" id="btn-inspector-deselect-all">${window._t("inspector_deselect_all")}</button>
            </div>
        </div>
    `}let t=e.getStagedBa2Sources(),i=t.map(c=>`
        <option value="${E(c.inspectPath)}" ${e.normalizeArchiveKey(c.inspectPath)===e.normalizeArchiveKey(e.inspectedBa2Path)?"selected":""}>${v(c.name)}</option>
    `).join(""),o=E(e.inspectorFilter||""),n=e.getArchiveSelectionKey(),a=n&&e.getEffectiveSelectionPaths(n).length>0,r=jt(e);return`
        <div class="bundle-inspector-pathbar">
            ${t.length>=2?`
                <select id="bundle-staged-ba2-select" class="bundle-field bundle-staged-ba2-select" title="${E(window._t("staged_items",t.length))}">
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
    `}function Zn(e,{unified:t=!1}={}){let i=!!e.inspectedFolderPath,o=i?e.inspectedFolderPath:e.inspectedBa2Path;if(e.inspectorLoading)return`<div class="ba2-explorer-empty">${v(window._t("inspector_loading"))}</div>`;if(!o)return t?"":`<div class="ba2-explorer-empty">${v(Ui(e))}</div>`;let n=i?"":e.getArchiveSelectionKey(),a=!i&&n?e.getOverlayAdditions(n):[];if((!e.ba2Contents||e.ba2Contents.length===0)&&a.length===0){let $=i?window._t("inspector_folder_empty"):window._t("no_ba2_selected");return`<div class="ba2-explorer-empty">${v($)}</div>`}let r=e.inspectorFilter||"",s=Array.isArray(e.ba2Contents)?[...e.ba2Contents]:[];if(a.length>0){let $=new Set(s.map(k=>Jt(k.path)));for(let{path:k}of a)$.has(k)||(s.push({path:k,unpackedSize:0,added:!0}),$.add(k))}if(r&&(s=s.filter($=>en(String($.path||""),r))),s.length===0)return`<div class="ba2-explorer-empty">${v(window._t("inspector_no_matches"))}</div>`;let c=Qt(s),m=tn(c,"",e,1,!1);if(!m)return`<div class="ba2-explorer-empty">${v(window._t("inspector_no_matches"))}</div>`;let l=o.split(/[\\/]/).pop();if(i){let $=e.getArchiveSelectionKey(),k=!!e.inspectorFilter,b=k?e.getFilteredEntryCount():e.ba2TotalPaths.get($)||s.length,S=k?e.getFilteredSelectedCount($):e.getSelectedCount($),f=Yt(b,S);return`
            <div class="ba2-file-entry ba2-file-entry--unified ba2-file-entry--folder">
                <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                    <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                        ${f.checked?"checked":""}
                        ${f.indeterminate?'data-indeterminate="true"':""}>
                    <i data-lucide="folder" class="ba2-tree-archive-icon"></i>
                    <span class="ba2-tree-archive-name">${v(l)}</span>
                </div>
                <div class="ba2-tree-children">${m}</div>
            </div>
        `}let p=e.getArchiveSelectionKey(),w=!!e.inspectorFilter,y=w?e.getFilteredEntryCount():e.ba2TotalPaths.get(p)||s.length,u=w?e.getFilteredSelectedCount(p):e.getSelectedCount(p),h=Yt(y,u);return t?`
            <div class="ba2-file-entry ba2-file-entry--unified">
                <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                    <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                        ${h.checked?"checked":""}
                        ${h.indeterminate?'data-indeterminate="true"':""}>
                    <i data-lucide="file-archive" class="ba2-tree-archive-icon"></i>
                    <span class="ba2-tree-archive-name">${v(l)}</span>
                </div>
                <div class="ba2-tree-children">${m}</div>
            </div>
        `:`
        <div class="ba2-file-entry">
            <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                    ${h.checked?"checked":""}
                    ${h.indeterminate?'data-indeterminate="true"':""}>
                <i data-lucide="file-archive" class="ba2-tree-archive-icon"></i>
                <span class="ba2-tree-archive-name">${v(l)}</span>
            </div>
            <div class="ba2-tree-children">${m}</div>
        </div>
    `}function Gn(e){let t=e.selectedMods.size+e.externalFiles.size+e.selectedFolders.size,i=e.getStagedBa2Sources();if(t===0)return`
            <div class="file-entry-unified file-entry-unified--empty">
                <div class="file-entry-empty">
                    <i data-lucide="package-plus"></i>
                    <div class="file-entry-empty-title">${window._t("workspace_empty")}</div>
                    <div class="file-entry-empty-hint">${window._t("file_entry_drop_hint")}</div>
                </div>
            </div>
        `;let o=!!(e.inspectedBa2Path||e.inspectedFolderPath),n="";o?n=`
            <div class="ba2-inspector-split">
                <div class="ba2-explorer-tree">${Zn(e,{unified:!0})}</div>
                ${Qn(e)}
            </div>
            <div id="ba2-audio-dock-slot">${ti(e)}</div>
        `:i.length>0?n=`
            <div class="file-entry-hint">${v(window._t("file_entry_expand_ba2"))}</div>
        `:e.selectedFolders.size>0?n=`
            <div class="file-entry-hint">${v(window._t("file_entry_expand_folder"))}</div>
        `:n=`
            <div class="file-entry-hint">${v(window._t("file_entry_folders_only"))}</div>
        `;let a=Oi(e);return`
        <div class="file-entry-unified">
            ${a?`<div class="file-entry-staged-roots">${a}</div>`:""}
            <div class="file-entry-inspect">${n}</div>
        </div>
    `}function Xe(e){let t=String(e||"").split("/");return t[t.length-1]||e}var Jn=new Set(["mp3","wav","ogg","flac","xwm","fuz"]);function Wi(e){let t=String(e||"").split(".").pop().toLowerCase();return Jn.has(t)?"file-audio":"file"}function lt(e){let t=Math.max(0,Math.floor(Number(e)||0)),i=Math.floor(t/60),o=t%60;return`${i}:${String(o).padStart(2,"0")}`}function Zt(e){return e?e>=1e3?`${(e/1e3).toFixed(e%1e3===0?0:1)} kHz`:`${e} Hz`:""}function Qn(e){let t=!!(e.inspectedBa2Path&&e.previewPath),i=e.previewResult?.kind==="audio",o=e.previewResult?.kind==="swf",n=o?window._t("preview_extract_swf"):window._t("preview_extract_file"),a=o?window._t("preview_extract_swf_hint"):window._t("preview_extract_file"),r=t&&!i?`<button type="button" class="bundle-text-btn ba2-preview-extract" id="btn-preview-extract" title="${E(a)}">${v(n)}</button>`:"",s;if(!e.previewPath)s=`<div class="ba2-preview-empty">${v(window._t("preview_hint"))}</div>`;else if(e.previewLoading)s=`
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${v(Xe(e.previewPath))}</div>
            </div>
            <div class="ba2-preview-empty">${v(window._t("preview_loading"))}</div>
        `;else if(e.previewResult?.kind==="image"&&e.previewResult.dataUrl){let w=e.previewResult,y=[];w.width&&w.height&&y.push(`${w.width}\xD7${w.height}`),w.format&&y.push(w.format),w.mips&&y.push(window._t("preview_mips",w.mips)),w.size&&y.push(we(w.size));let u=w.width&&w.height&&Math.max(w.width,w.height)<=256;s=`
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${v(Xe(e.previewPath))}</div>
                <div class="ba2-preview-meta">${v(y.join(" \xB7 "))}</div>
            </div>
            <div class="ba2-preview-stage${u?" ba2-preview-stage--small":""}"><img alt="" src="${E(w.dataUrl)}"></div>
        `}else if(e.previewResult?.kind==="audio")s=qi(e,e.previewResult);else if(e.previewResult?.kind==="material")s=Gi(e,e.previewResult);else if(e.previewResult?.kind==="hex")s=Vi(e,e.previewResult);else if(e.previewResult?.kind==="swf")s=ni(e,e.previewResult);else if(e.previewResult?.kind==="mesh")s=ii(e,e.previewResult);else if(e.previewResult?.kind==="text"){let w=e.previewResult;s=Et({idPrefix:"ba2-text-font",name:Xe(e.previewPath),meta:we(w.size),text:w.text,truncated:w.truncated,showPopout:!0})}else{let w=e.previewResult,y=[];w?.format&&y.push(w.format),w?.width&&w?.height&&y.push(`${w.width}\xD7${w.height}`),w?.size&&y.push(we(w.size));let u=Xn(w?.error);s=`
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${v(Xe(e.previewPath))}</div>
                ${y.length?`<div class="ba2-preview-meta">${v(y.join(" \xB7 "))}</div>`:""}
            </div>
            <div class="ba2-preview-empty">${v(u)}</div>
        `}let c=i||e.previewLoading&&ei(e.previewPath),m=!e.previewPath||c&&!e._audioInfoOpen?" ba2-preview-pane--hidden":"",p=!e.previewLoading&&["mesh","image","swf"].includes(e.previewResult?.kind)?`<button type="button" class="bundle-text-btn ba2-preview-popout" data-preview-popout>${v(window._t("bundle_preview_popout"))}</button>`:"";return`
        <aside class="ba2-preview-pane${m}">
            ${s}
            ${p||r?`<div class="ba2-preview-footer">${p}${r}</div>`:""}
        </aside>
    `}function qi(e,t){let i=t.audio||{},o=[];i.codec&&o.push(i.codec),i.sampleRate&&o.push(Zt(i.sampleRate)),i.channels===1?o.push(window._t("preview_audio_mono")):i.channels===2?o.push(window._t("preview_audio_stereo")):i.channels&&o.push(window._t("preview_audio_channels",i.channels)),i.duration&&o.push(lt(i.duration)),t.size&&o.push(we(t.size));let n=[];i.codec&&n.push([window._t("preview_audio_codec"),i.codec]),i.sampleRate&&n.push([window._t("preview_audio_sample_rate"),Zt(i.sampleRate)]),i.channels&&n.push([window._t("preview_audio_channels_label"),i.channels===1?window._t("preview_audio_mono"):i.channels===2?window._t("preview_audio_stereo"):String(i.channels)]),i.duration&&n.push([window._t("preview_audio_duration"),lt(i.duration)]),t.size&&n.push([window._t("preview_audio_size"),we(t.size)]);let a=n.map(([s,c])=>`
            <div class="ba2-audio-row">
                <span class="ba2-audio-label">${v(s)}</span>
                <span class="ba2-audio-value">${v(String(c))}</span>
            </div>`).join(""),r=i.lipBytes?`<div class="ba2-preview-note">${v(window._t("preview_audio_lip",we(i.lipBytes)))}</div>`:"";return`
        ${Ye(e,o.join(" \xB7 "))}
        ${a?`<div class="ba2-audio-info">${a}</div>`:""}
        ${r}
        <div class="ba2-preview-audio-hint">${v(window._t("preview_audio_space_hint"))}</div>
    `}function ei(e){let t=String(e||"").split(".").pop().toLowerCase();return Jn.has(t)}function Ki(e,t){let i=[],o=String(e.previewPath||"").split("/").filter(Boolean);return o.length>1&&i.push(o[o.length-2]),t.codec&&i.push(t.codec),t.sampleRate&&i.push(Zt(t.sampleRate)),t.channels===1?i.push(window._t("preview_audio_mono")):t.channels===2?i.push(window._t("preview_audio_stereo")):t.channels&&i.push(window._t("preview_audio_channels",t.channels)),t.silent&&i.push(window._t("preview_audio_silent_label")),i.join(" \u2022 ")}function ti(e){let t=e.previewResult?.kind==="audio",i=!t&&e.previewLoading&&ei(e.previewPath);if(!t&&!i)return"";let o=t?e.previewResult:{},n=o.audio||{},a=o.audioUrl?`https://f76manager.app/${o.audioUrl}`:"",r=n.duration?lt(n.duration):"0:00",s=Math.round((e._audioVolume??1)*100),c=window._t("preview_audio_play"),m=i?window._t("preview_loading"):Ki(e,n),l=i?"disabled":"";return`
        <div class="ba2-audio-dock${i?" ba2-audio-dock--loading":""}">
            ${t?`<audio preload="metadata" class="ba2-preview-audio-hidden" id="ba2-preview-audio"
                data-audio-url="${E(a)}"></audio>`:""}
            <input type="range" class="ba2-audio-slider ba2-audio-seek" id="ba2-audio-seek"
                min="0" max="10000" value="0" step="1" style="--value: 0%" ${l}
                title="${E(window._t("preview_audio_seek"))}" aria-label="${E(window._t("preview_audio_seek"))}">
            <div class="ba2-audio-player" id="ba2-audio-player">
                <div class="ba2-audio-dock-info">
                    <div class="ba2-audio-dock-art"><i data-lucide="audio-lines"></i></div>
                    <div class="ba2-audio-dock-text">
                        <div class="ba2-audio-dock-name" title="${E(e.previewPath||"")}">${v(Xe(e.previewPath))}</div>
                        <div class="ba2-audio-dock-sub">${v(m)}</div>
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
    `}function Ye(e,t){return`
        <div class="ba2-preview-header">
            <div class="ba2-preview-name">${v(Xe(e.previewPath))}</div>
            ${t?`<div class="ba2-preview-meta">${v(t)}</div>`:""}
        </div>
    `}function Vn(e){let t=`preview_role_${e||"texture"}`,i=window._t(t);return i===t?window._t("preview_role_texture"):i}function Gi(e,t){let i=t.material||{},o=Array.isArray(i.textures)?i.textures:[],n=e.previewMaterialZoom;if(n!=null&&o[n]?.dataUrl){let c=o[n];return`
            ${Ye(e,Vn(c.role))}
            <button type="button" class="bundle-text-btn" id="btn-preview-material-back">${v(window._t("preview_material_back"))}</button>
            <div class="ba2-preview-stage"><img alt="" src="${E(c.dataUrl)}"></div>
            <div class="ba2-preview-note">${v(c.path||"")}</div>
        `}let a=[i.signature,i.version?`v${i.version}`:""].filter(Boolean).join(" "),r=o.map((c,m)=>{let l=c.dataUrl?`<button type="button" class="ba2-material-thumb" data-material-texture="${m}"><img alt="" src="${E(c.dataUrl)}"></button>`:`<div class="ba2-material-thumb ba2-material-thumb--missing">${v(window._t("preview_texture_missing"))}</div>`,p=c.found?c.archive||"":window._t("preview_texture_missing");return`
            <div class="ba2-material-row">
                ${l}
                <div class="ba2-material-copy">
                    <div class="ba2-material-role">${v(Vn(c.role))}</div>
                    <div class="ba2-material-path" title="${E(c.path||"")}">${v(c.path||"")}</div>
                    <div class="ba2-material-where">${v(p)}</div>
                </div>
            </div>
        `}).join(""),s=i.template?`<div class="ba2-preview-note">${v(i.template)}</div>`:"";return`
        ${Ye(e,a)}
        ${s}
        <div class="ba2-material-list">${r||`<div class="ba2-preview-empty">${v(window._t("preview_unavailable"))}</div>`}</div>
    `}function Vi(e,t){let i=Math.min(t.size||0,4096),o=t.error==="mesh_too_large"?window._t("preview_mesh_too_large"):t.error==="audio_decode_failed"?window._t("preview_audio_decode_failed"):t.error==="audio_codec_unsupported"?window._t("preview_audio_codec_unsupported"):t.error==="hkx_unsupported"?window._t("preview_hkx_unsupported"):t.error==="not_swf"||t.error==="swf_parse"||t.error==="swf_decompress"?window._t("preview_swf_failed"):window._t("preview_hex_note",we(i),we(t.size));return`
        ${Ye(e,we(t.size))}
        <div class="ba2-preview-note">${v(o)}</div>
        <pre class="ba2-preview-text ba2-preview-hex">${v(Xi(t.hex))}</pre>
    `}function ni(e,t){let i=t.swf||{},o=e.previewSwfTab||"pictures",n=Array.isArray(i.images)?i.images:[],a=Array.isArray(i.scripts)?i.scripts:[],r=Array.isArray(i.texts)?i.texts:[],s=Array.isArray(i.symbols)?i.symbols:[],c=[];i.version&&c.push(`SWF ${i.version}`),i.stageWidth&&i.stageHeight&&c.push(`${i.stageWidth}\xD7${i.stageHeight}`),i.frameCount&&c.push(window._t("preview_swf_frames",i.frameCount)),t.size&&c.push(we(t.size));let m=(w,y)=>`<button type="button" class="bundle-text-btn ba2-swf-tab${o===w?" ba2-swf-tab--on":""}" data-swf-tab="${w}">${v(y)}</button>`,l=`
        <div class="ba2-swf-tabs">
            ${m("pictures",window._t("preview_swf_pictures"))}
            ${m("code",window._t("preview_swf_code"))}
            ${m("text",window._t("preview_swf_text"))}
        </div>
    `,p="";if(o==="code"){let w=Math.min(Math.max(0,Number(e.previewSwfScriptIndex)||0),Math.max(0,a.length-1)),y=a.map(($,k)=>`<option value="${k}"${k===w?" selected":""}>${v($.name||window._t("preview_swf_script",k+1))}</option>`).join(""),u=a[w]?.text||window._t("preview_swf_no_code"),h=i.truncated?`<div class="ba2-preview-note">${v(window._t("preview_swf_truncated"))}</div>`:"";p=`
            ${a.length>1?`<select class="ba2-swf-script-select" id="ba2-swf-script-select">${y}</select>`:""}
            ${h}
            <pre class="ba2-preview-text ba2-swf-code">${v(u)}</pre>
        `}else if(o==="text"){let w=r.map(u=>`<li>${v(u)}</li>`).join(""),y=s.map(u=>`<li>${v(u)}</li>`).join("");p=`
            <div class="ba2-swf-text-block">
                <div class="ba2-swf-text-title">${v(window._t("preview_swf_strings"))}</div>
                ${w?`<ul class="ba2-swf-text-list">${w}</ul>`:`<div class="ba2-preview-empty">${v(window._t("preview_swf_no_text"))}</div>`}
            </div>
            <div class="ba2-swf-text-block">
                <div class="ba2-swf-text-title">${v(window._t("preview_swf_symbols"))}</div>
                ${y?`<ul class="ba2-swf-text-list">${y}</ul>`:`<div class="ba2-preview-empty">${v(window._t("preview_swf_no_symbols"))}</div>`}
            </div>
        `}else{let w=e.previewSwfImageZoom,y=Array.isArray(i.stageFrames)&&i.stageFrames.length?i.stageFrames:i.stageDataUrl?[i.stageDataUrl]:[];if(w==="stage"&&y[0]){let u=Math.max(1,Number(i.fps)||12),$=y.length>1?oi({duration:y.length/u}):"";p=`
                <button type="button" class="bundle-text-btn" id="btn-preview-swf-back">${v(window._t("preview_material_back"))}</button>
                <div class="ba2-preview-stage ba2-swf-checker"><img id="ba2-swf-stage-img" alt="" src="${E(y[0])}"></div>
                ${$}
                <div class="ba2-preview-note">${v(window._t("preview_swf_stage"))}</div>
            `}else if(w!=null&&n[w]?.dataUrl){let u=n[w],h=[u.name,u.width&&u.height?`${u.width}\xD7${u.height}`:"",u.format].filter(Boolean).join(" \xB7 ");p=`
                <button type="button" class="bundle-text-btn" id="btn-preview-swf-back">${v(window._t("preview_material_back"))}</button>
                <div class="ba2-preview-stage ba2-swf-checker"><img alt="" src="${E(u.dataUrl)}"></div>
                <div class="ba2-preview-note">${v(h)}</div>
            `}else{let u=i.stageDataUrl?`<div class="ba2-material-row">
                    <button type="button" class="ba2-material-thumb ba2-swf-checker" data-swf-image="stage"><img alt="" src="${E(i.stageDataUrl)}"></button>
                    <div class="ba2-material-copy">
                        <div class="ba2-material-role">${v(window._t("preview_swf_stage"))}</div>
                        <div class="ba2-material-path">${v(`${i.stageWidth||0}\xD7${i.stageHeight||0}`)}</div>
                    </div>
                </div>`:"",h=n.map(($,k)=>{let b=$.dataUrl?`<button type="button" class="ba2-material-thumb ba2-swf-checker" data-swf-image="${k}"><img alt="" src="${E($.dataUrl)}"></button>`:`<div class="ba2-material-thumb ba2-material-thumb--missing">${v(window._t("preview_unavailable"))}</div>`,S=$.width&&$.height?`${$.width}\xD7${$.height}`:"";return`
                    <div class="ba2-material-row">
                        ${b}
                        <div class="ba2-material-copy">
                            <div class="ba2-material-role">${v($.name||window._t("preview_swf_bitmap",$.id??k))}</div>
                            <div class="ba2-material-path">${v([S,$.format].filter(Boolean).join(" \xB7 "))}</div>
                        </div>
                    </div>
                `}).join("");p=`
                <div class="ba2-material-list">
                    ${u}${h||(i.stageDataUrl?"":`<div class="ba2-preview-empty">${v(window._t("preview_swf_no_pictures"))}</div>`)}
                </div>
            `}}return`
        ${Ye(e,c.join(" \xB7 "))}
        ${l}
        ${p}
    `}function Xi(e){let t="";try{t=atob(e||"")}catch{return""}let i=[];for(let o=0;o<t.length;o+=16){let n=[],a="";for(let r=0;r<16;r++)if(o+r<t.length){let s=t.charCodeAt(o+r);n.push(s.toString(16).padStart(2,"0")),a+=s>=32&&s<127?t[o+r]:"."}else n.push("  ");i.push(`${o.toString(16).padStart(8,"0")}  ${n.join(" ")}  ${a}`)}return i.join(`
`)}function Yi(e){let t=e.textureStatus||"ok";if(t==="ok")return"";let i=e.texturePath||e.material||"";return t==="material_not_found"?window._t("preview_tex_material_not_found",i):t==="no_diffuse"?window._t("preview_tex_no_diffuse",i):t==="texture_not_found"?window._t("preview_tex_not_found",i):t==="decode_failed"?window._t("preview_tex_decode_failed",i,e.textureFormat||""):window._t("preview_tex_no_material")}function ii(e,t){let i=t.mesh||{},o=Array.isArray(i.shapes)?i.shapes:[],n=!!e._meshModelVisible&&o.length>0,a=n?o:[],r=i.bones&&Array.isArray(i.bones.names)?i.bones.names.length:0,s=i.animation||null,c=s&&Number(s.frameCount)>1&&Number(s.duration)>0,m=!!s&&r>0,l=r>0&&a.length===0,p=[...new Set(a.map(x=>x.material).filter(Boolean))],w=l?c?window._t("preview_animation",r,lt(s.duration)):window._t("preview_skeleton",r):window._t("preview_mesh_stats",a.length,i.vertexCount||0,i.triangleCount||0),y=i.skipped?`<div class="ba2-preview-note">${v(window._t("preview_shapes_skipped",i.skipped))}</div>`:"",u=c&&s.trimmed?`<div class="ba2-preview-note">${v(window._t("preview_hkx_trimmed"))}</div>`:"",h=i.modelStatus||"",$=h==="not_found"?`<div class="ba2-preview-note">${v(window._t("preview_hkx_model_not_found"))}</div>`:h==="no_match"?`<div class="ba2-preview-note">${v(window._t("preview_hkx_model_no_match"))}</div>`:n&&i.modelPath?`<div class="ba2-preview-note" title="${E(i.modelPath)}">${v(i.modelPath.split("/").pop())}</div>`:"",k=p.length?`<div class="ba2-preview-note" title="${E(p.join(`
`))}">${v(p[0])}${p.length>1?` +${p.length-1}`:""}</div>`:"",b=a.map(x=>Yi(x)).filter(Boolean),S=b.length?`<ul class="ba2-preview-reasons">${b.map(x=>`<li>${v(x)}</li>`).join("")}</ul>`:"",f=l?"":`<button type="button" class="bundle-text-btn" id="btn-mesh-wire">${v(window._t("preview_wireframe"))}</button>`,g=!!e._meshModelLoading,R=m?`<button type="button" class="bundle-text-btn${n?" ba2-preview-mesh-tool--on":""}" id="btn-mesh-model" ${g?"disabled":""}>${v(g?window._t("preview_hkx_model_loading"):n?window._t("preview_hkx_hide_model"):window._t("preview_hkx_show_model"))}</button>`:"",A=c?oi(s):"";return`
        ${Ye(e,w)}
        ${k}
        ${$}
        ${S}
        ${y}
        ${u}
        <div class="ba2-preview-stage ba2-preview-stage--mesh" id="ba2-mesh-stage"></div>
        ${A}
        <div class="ba2-preview-mesh-tools">
            ${R}
            ${f}
            <button type="button" class="bundle-text-btn" id="btn-mesh-reset">${v(window._t("preview_reset_view"))}</button>
            <span class="ba2-preview-mesh-hint">${v(window._t("preview_mesh_controls"))}</span>
        </div>
    `}function oi(e){let t=Number(e.duration)||0,i=lt(t),o=window._t("preview_audio_play");return`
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
    `}function ai(e){let t=e.inspectorFilter||"",i=e.ba2Contents||[];return t&&(i=i.filter(o=>en(String(o.path||""),t))),i}function ji(e,t){if(!t)return e;let i=t.split("/").filter(Boolean),o=e;for(let n of i){if(!o.folders[n])return null;o=o.folders[n]}return o}function Zi(e,{foldersWithSubfoldersOnly:t=!1}={}){let i=ai(e);if(!i.length)return[];let o=Qt(i),n=[],a=(r,s)=>{for(let c of Object.keys(r.folders).sort((m,l)=>m.localeCompare(l))){let m=r.folders[c],l=s?`${s}/${c}`:c,p=Object.keys(m.folders).length>0;(!t||p)&&n.push(l),a(m,l)}};return a(o,""),n}function Ji(e,t){let i=ai(e);if(!i.length)return"";let o=Qt(i),n=ji(o,t);if(!n)return"";let a=t.split("/").filter(Boolean).length+1;return tn(n,t,e,a,!1)}var je={renderInspectorContent:Gn,renderInspectorToolbar:Kn,renderInspectorPathFooter:qn,renderMeshPreview:ii,renderSwfPreview:ni,formatBa2Size:we,previewNoneMessage:Xn,renderExplorerTreeHtml:Hi,getInspectorCountLabel:jt,renderFolderChildrenHtml:Ji,collectFolderPaths:Zi,renderPreviewPaneHtml:Qn,renderAudioDockHtml:ti,render(e,t){if(e.isCreating)return this.renderWizard(e,t);let i=(t?.mods??[]).filter(a=>a.isBundle);if(i.length===0)return`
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
                </div>`;let o=window._t("search_creations_placeholder")||window._t("search_mods_placeholder")||"Search creations\u2026",n=String(e.lastSearchTerm||"");return`
            <div class="bundle-page mods-page animate-fade" onclick="document.querySelectorAll('.bundle-menu-dropdown').forEach(e => e.remove())">
                <div class="mods-toolbar">
                    <div class="toolbar-left">
                        <div class="search-box">
                            <i data-lucide="search"></i>
                            <input type="text" id="bundles-search" placeholder="${E(o)}" value="${E(n)}">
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
                                    <th>${window._t("name")}</th>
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
        `},renderBundleRow(e){let t=e.status==="enabled",i=e.originalName||"",o=String(e.name||i||"").replace(/^Bundles\//i,"").replace(/\.ba2$/i,""),n=String(i||"").replace(/^Bundles\//i,""),a=t?window._t("in_mod_list"):window._t("storage_only"),r=e.version&&String(e.version).trim()?String(e.version).trim():"-",s=(o+" "+i+" "+n+" "+a+" "+r).toLowerCase(),c=E(i),m=E(e.status||""),l=Kt(i),p=Kt(e.status||"disabled");return`
            <tr class="mod-row bundle-row ${t?"":"mod-disabled"}" data-name="${c}" data-status="${m}" data-search-text="${E(s)}" draggable="false">
                <td class="drag-handle-cell">
                    <div class="drag-handle-wrapper" data-name="${c}">
                        <i data-lucide="grip-vertical"></i>
                    </div>
                </td>
                <td class="checkbox-cell" onclick="event.stopPropagation();">
                    <input type="checkbox" class="mod-select" ${t?"checked":""} onclick="window.handleToggleBundle('${l}', '${p}'); event.stopPropagation();">
                </td>
                <td class="mod-name-cell">
                    <div class="mod-name-wrapper">
                        <span class="mod-name" title="${E(o)}">${v(o)}</span>
                        <span class="mod-sep" style="display:none">/</span>
                        <span class="mod-filename" title="${E(i)}" style="display:none">${v(n)}</span>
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
                            <button type="button" class="btn-icon bundle-menu-trigger" title="${E(window._t("actions"))}" data-name="${c}" data-status="${m}" onclick="window.nuclearOpenBundleMenu(this); event.stopPropagation();" onpointerdown="event.stopPropagation();" onmousedown="event.stopPropagation();">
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
        `},renderWizard(e,t){let i=Array.from(e.selectedMods),o=Array.from(e.externalFiles),n=Array.from(e.selectedFolders||[]),a=i.length+o.length+n.length;if(e.isPickingInternal)return this.renderInternalPicker(e,t);let r=window._t("bundle_format_auto"),s=e.editingBundle,c=e.canCreateBundle(),m=e.canUseArchiveSelection(),l=e.canExtractSelection(),p=E(window._t("create_ba2_info_label")),w=v(window._t("create_ba2_info"));return`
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
                                <div class="bundle-create-info-popover" id="create-ba2-info-popover" role="tooltip" hidden>${w}</div>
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
                                    <button type="button" class="mods-actions-item" id="btn-menu-select-all" ${m?"":"disabled"}>
                                        <i data-lucide="list-checks"></i>
                                        <span>${window._t("inspector_select_all")}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-deselect-all" ${m?"":"disabled"}>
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
                                ${e.inspectedBa2Path||e.inspectedFolderPath?Kn(e):""}
                            </div>
                            <span class="bundle-workspace-count">${window._t("total_items")}: ${a}</span>
                        </div>
                        <div class="widget-content bundle-file-entry-body">
                            <div class="staged-list file-entry-drop" id="staged-drop-zone">
                                <div id="ba2-inspector-root">
                                    ${Gn(e)}
                                </div>
                            </div>
                            <div id="file-entry-path-footer" class="file-entry-path-footer">${qn(e)}</div>
                        </div>
                    </div>
                </div>
            </div>
        `},renderInternalPicker(e,t){let i=(t?.mods??[]).filter(n=>n.type==="ba2"&&!n.isBundle),o=e.getStagedModCount();return`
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
                        `:i.map(n=>{let a=e.isModStaged(n.originalName);return`
                                <div class="picker-item ${a?"selected":""}" data-name="${n.originalName}" style="padding: 16px; background: rgba(255,255,255,0.03); border-radius: 10px; border: 1px solid rgba(255,255,255,0.05); cursor: pointer; display: flex; align-items: center; gap: 16px;">
                                    <div class="picker-checkbox" style="width: 20px; height: 20px; border-radius: 4px; border: 2px solid ${a?"var(--primary-green)":"rgba(255,255,255,0.2)"}; background: ${a?"var(--primary-green)":"transparent"}; display: flex; align-items: center; justify-content: center;">
                                        ${a?'<i data-lucide="check" style="width: 14px; color: #121212;"></i>':""}
                                    </div>
                                    <div style="flex: 1; min-width: 0;">
                                        <div style="font-weight: 600; font-size: 1rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;">${n.name}</div>
                                        <div style="font-size: 0.75rem; color: var(--text-muted); opacity: 0.7;">${n.originalName}</div>
                                    </div>
                                </div>
                            `}).join("")}
                    </div>
                </div>
            </div>
        `}};function St(e){let t=atob(e||""),i=new Uint8Array(t.length);for(let o=0;o<t.length;o++)i[o]=t.charCodeAt(o);return i}function Me(e){let t=St(e);return new Float32Array(t.buffer,t.byteOffset,Math.floor(t.byteLength/4))}function Qi(e){let t=St(e);return new Uint32Array(t.buffer,t.byteOffset,Math.floor(t.byteLength/4))}function eo(e){let t=St(e);return new Int32Array(t.buffer,t.byteOffset,Math.floor(t.byteLength/4))}function to(e){let t=St(e);return new Uint16Array(t.buffer,t.byteOffset,Math.floor(t.byteLength/2))}function no(e,t,i,o,n,a){let r=e[t],s=e[t+1],c=e[t+2],m=e[t+3],l=e[t+4],p=e[t+5],w=e[t+6],y=e[t+7],u=e[t+8],h=e[t+9],$=e[t+10],k=e[t+11],b=i[o],S=i[o+1],f=i[o+2],g=i[o+3],R=i[o+4],A=i[o+5],x=i[o+6],F=i[o+7],N=i[o+8],X=i[o+9],ne=i[o+10],L=i[o+11];n[a]=r*b+s*R+c*N,n[a+1]=r*S+s*A+c*X,n[a+2]=r*f+s*x+c*ne,n[a+3]=r*g+s*F+c*L+m,n[a+4]=l*b+p*R+w*N,n[a+5]=l*S+p*A+w*X,n[a+6]=l*f+p*x+w*ne,n[a+7]=l*g+p*F+w*L+y,n[a+8]=u*b+h*R+$*N,n[a+9]=u*S+h*A+$*X,n[a+10]=u*f+h*x+$*ne,n[a+11]=u*g+h*F+$*L+k}function nn(e,t){let i=new Float32Array(16);for(let o=0;o<4;o++)for(let n=0;n<4;n++)i[o*4+n]=e[n]*t[o*4]+e[4+n]*t[o*4+1]+e[8+n]*t[o*4+2]+e[12+n]*t[o*4+3];return i}function io(e,t,i){let o=Math.cos(i),n=Math.sin(i);return new Float32Array([o,n,0,0,-n,o,0,0,0,0,1,0,e-o*e+n*t,t-n*e-o*t,0,1])}function oo(e,t,i,o){let n=1/Math.tan(e/2),a=new Float32Array(16);return a[0]=n/Math.max(t,.01),a[5]=n,a[10]=(o+i)/(i-o),a[11]=-1,a[14]=2*o*i/(i-o),a}function ao(e,t,i){let o=$e(ct(e,t)),n=$e(Oe(i,o)),a=Oe(o,n);return new Float32Array([n[0],a[0],o[0],0,n[1],a[1],o[1],0,n[2],a[2],o[2],0,-At(n,e),-At(a,e),-At(o,e),1])}function ct(e,t){return[e[0]-t[0],e[1]-t[1],e[2]-t[2]]}function At(e,t){return e[0]*t[0]+e[1]*t[1]+e[2]*t[2]}function Oe(e,t){return[e[1]*t[2]-e[2]*t[1],e[2]*t[0]-e[0]*t[2],e[0]*t[1]-e[1]*t[0]]}function $e(e){let t=Math.hypot(e[0],e[1],e[2])||1;return[e[0]/t,e[1]/t,e[2]/t]}var so=`#version 300 es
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
    vNrm = nrm;
    vPos = pos;
    vUv = aUv;
    gl_Position = uMvp * vec4(pos, 1.0);
    gl_PointSize = uPointSize;
}`,ro=`#version 300 es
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
out vec4 oColor;
void main() {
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
    oColor = vec4(shaded, 1.0);
}`;function ui(e,t,i={}){let o=document.createElement("canvas");o.tabIndex=0,e.appendChild(o);let n=o.getContext("webgl2",{antialias:!0,alpha:!1});if(!n)return e.textContent=typeof window._t=="function"?window._t("preview_webgl_unavailable"):"WebGL2 is not available.",{dispose(){},setWireframe(){},reset(){},setLook(){}};let a=Co(n,so,ro),r=n.getUniformLocation(a,"uMvp"),s=n.getUniformLocation(a,"uHasTex"),c=n.getUniformLocation(a,"uWire"),m=n.getUniformLocation(a,"uPointSize"),l=n.getUniformLocation(a,"uSkinned"),p=n.getUniformLocation(a,"uBones"),w=n.getUniformLocation(a,"uBoneCount"),y=n.getUniformLocation(a,"uTex"),u=n.getUniformLocation(a,"uLookMode"),h=n.getUniformLocation(a,"uLookColor"),$=n.getUniformLocation(a,"uLookAlpha"),k=n.getUniformLocation(a,"uLookStrength"),b=n.getUniformLocation(a,"uEye"),S=n.getUniformLocation(a,"uMarkerPass"),f=(t.textures||[]).map(d=>({url:d,tex:null,ready:!1})),g=(t.shapes||[]).map(d=>sn(n,d)),R=g.filter(d=>ci(d.name)),A=g.filter(d=>!ci(d.name)),x=[],F=[],N=0,X=[.15,1,.35],ne=.55,L=1,P="none",U=1.5,D=dt,Y="",B=!0,z=!1,q=!1,te="block",K=0,M=0,O=0,G=0,ue=0,be=0,Ae=0,me=[0,0,0],pt=!1,Re=on(t.markers,t.marker),pn="move",ye=typeof i.onMarkerEdit=="function"?i.onMarkerEdit:null,Se=null,Ge=new Float32Array(16);Ge[0]=Ge[5]=Ge[10]=Ge[15]=1;let De=new Float32Array(16);De[0]=De[5]=De[10]=De[15]=1;let _i=A.some(d=>d.skinned),j=t.animation&&t.animation.positions?{duration:Math.max(0,Number(t.animation.duration)||0),frameCount:Math.max(0,Number(t.animation.frameCount)||0),trimmed:!!t.animation.trimmed,frames:Me(t.animation.positions),matrices:t.animation.matrices?Me(t.animation.matrices):null,inverseBind:t.animation.inverseBind?Me(t.animation.inverseBind):null}:null,ce=t.bones&&t.bones.positions?Mo(n,t.bones,{dynamic:!!j}):null;f.forEach(d=>Ro(n,d,()=>he()));let ve=ce?ce.count:j?.inverseBind?Math.floor(j.inverseBind.length/12):0,Ce=!!(_i&&j?.matrices&&j?.inverseBind&&ve>0),Pe=null,fe=Ce?new Float32Array(ve*12):null,pe=Ce?new Float32Array(ve*3*4):null;Ce&&(Pe=n.createTexture(),n.bindTexture(n.TEXTURE_2D,Pe),n.texParameteri(n.TEXTURE_2D,n.TEXTURE_MIN_FILTER,n.NEAREST),n.texParameteri(n.TEXTURE_2D,n.TEXTURE_MAG_FILTER,n.NEAREST),n.texParameteri(n.TEXTURE_2D,n.TEXTURE_WRAP_S,n.CLAMP_TO_EDGE),n.texParameteri(n.TEXTURE_2D,n.TEXTURE_WRAP_T,n.CLAMP_TO_EDGE),n.texImage2D(n.TEXTURE_2D,0,n.RGBA32F,ve*3,1,0,n.RGBA,n.FLOAT,null));let ae=lo(t),yi=[(ae.min[0]+ae.max[0])/2,(ae.min[1]+ae.max[1])/2,(ae.min[2]+ae.max[2])/2],mn=!!ce&&A.length===0,Ue=Math.max(ae.max[0]-ae.min[0],ae.max[1]-ae.min[1],ae.max[2]-ae.min[2],mn?1:.001)*.5,Be={yaw:.7,pitch:.45,distance:Ue/Math.tan(Math.PI/8)*1.15,center:yi.slice()},Q={yaw:Be.yaw,pitch:Be.pitch,distance:Be.distance,center:Be.center.slice()},Te=!1,et=!1,xe=!!(j&&j.frameCount>1&&j.duration>0),tt=!0,Le=0,nt=0,ze=0,mt=ce?new Float32Array(ve*3):null,ht=Ce?new Float32Array(ve*12):null;function Rt(d){if(!j||j.frameCount<=0||ve<=0)return;let _=Math.max(j.duration,1e-6),I=j.frameCount,C=d;tt?C=(C%_+_)%_:C=Math.min(Math.max(C,0),_);let T=Math.max(I-1,1),H=I<=1?0:C/_*T,W=Math.min(I-1,Math.max(0,Math.floor(H))),ee=Math.min(I-1,W+1),se=H-W;if(ce&&mt&&j.frames){let oe=ve*3,J=W*oe,re=ee*oe;for(let V=0;V<mt.length;V++){let Z=j.frames[J+V]||0,ie=j.frames[re+V]||Z;mt[V]=Z+(ie-Z)*se}n.bindBuffer(n.ARRAY_BUFFER,ce.positions),n.bufferSubData(n.ARRAY_BUFFER,0,mt)}if(Ce&&j.matrices&&j.inverseBind&&ht&&fe&&pe&&Pe){let oe=ve*12,J=W*oe,re=ee*oe;for(let V=0;V<ht.length;V++){let Z=j.matrices[J+V]||0,ie=j.matrices[re+V]||Z;ht[V]=Z+(ie-Z)*se}for(let V=0;V<ve;V++){no(ht,V*12,j.inverseBind,V*12,fe,V*12);let Z=V*12,ie=V*12;pe[ie]=fe[Z],pe[ie+1]=fe[Z+1],pe[ie+2]=fe[Z+2],pe[ie+3]=fe[Z+3],pe[ie+4]=fe[Z+4],pe[ie+5]=fe[Z+5],pe[ie+6]=fe[Z+6],pe[ie+7]=fe[Z+7],pe[ie+8]=fe[Z+8],pe[ie+9]=fe[Z+9],pe[ie+10]=fe[Z+10],pe[ie+11]=fe[Z+11]}n.activeTexture(n.TEXTURE1),n.bindTexture(n.TEXTURE_2D,Pe),n.texSubImage2D(n.TEXTURE_2D,0,0,0,ve*3,1,n.RGBA,n.FLOAT,pe)}}function wt(){return B&&!z&&P!=="none"&&P!=="arrow"&&x.length>0&&!Te}function gi(){return z&&P==="letter"&&x.length>0&&!Te}function xi(d){let _=34*He(U),I=me[0],C=me[1],T=me[2]+_*.5,H=$e(ct(Q.center,d)),W=$e(Oe(H,[0,0,1]));Number.isFinite(W[0])||(W=[1,0,0]);let ee=$e(Oe(W,H));return new Float32Array([W[0],W[1],W[2],0,H[0],H[1],H[2],0,ee[0],ee[1],ee[2],0,I-(W[0]*I+H[0]*C+ee[0]*T),C-(W[1]*I+H[1]*C+ee[1]*T),T-(W[2]*I+H[2]*C+ee[2]*T),1])}function hn(d){if(et)return;nt||(nt=d);let _=Math.min(.1,(d-nt)/1e3);nt=d;let I=!1;xe&&j&&(Le+=_,!tt&&Le>=j.duration&&(Le=j.duration,xe=!1),Rt(Le),I=!0),wt()&&!Se&&(Ae=(Ae+_*(Math.PI*2/4))%(Math.PI*2),I=!0),I&&he(),xe||wt()?ze=requestAnimationFrame(hn):ze=0}function Ct(){et||ze||!xe&&!wt()||(nt=0,ze=requestAnimationFrame(hn))}function wn(){let d=e.getBoundingClientRect(),_=Math.min(window.devicePixelRatio||1,2),I=Math.max(1,Math.floor(d.width*_)),C=Math.max(1,Math.floor(d.height*_));(o.width!==I||o.height!==C)&&(o.width=I,o.height=C),he()}function Pt(d){for(let _ of d)n.deleteBuffer(_.positions),n.deleteBuffer(_.normals),n.deleteBuffer(_.uvs),_.joints&&n.deleteBuffer(_.joints),_.weights&&n.deleteBuffer(_.weights),n.deleteBuffer(_.indices),n.deleteBuffer(_.lines),n.deleteVertexArray(_.vao);d.length=0}function bt(){Pt(x),x=[]}function vt(){let d=F.filter(_=>!R.includes(_));Pt(d),F=[]}function bn(d){let _=String(d||"").toLowerCase();return _==="letter"&&q&&Re&&Re.lettercenter?Re.lettercenter:Re&&Re[_]?Re[_]:null}function $i(d){let _=bn(d),I=d==="arrow"||d==="icon"||d==="letter"?D-(_&&Number.isFinite(Number(_.gap))?Number(_.gap):dt):0;if(_&&Number.isFinite(Number(_.tx)))return[Number(_.tx)+K,Number(_.ty)+M,Number(_.tz)+O+I];let C=(ae.min[0]+ae.max[0])*.5,T=(ae.min[1]+ae.max[1])*.5;if(d==="beam")return[C+K,T+M,ae.min[2]+O];if(d==="letter"){let H=34*He(U),ee=(ae.min[2]+ae.max[2])*.5-H*.5;return[C+K,T+M,ee+O+I]}return[C+K,T+M,ae.max[2]+D+O]}function Bt(d){bt();let _=String(d||"none").toLowerCase();if(_!=="beam"&&_!=="arrow"&&_!=="icon"&&_!=="letter")return;if(x=ho(_,ae,{markerHeight:U,markerGap:D,markerText:Y,markerFont:te,markerCenter:q,markerFaceCamera:z,markerOffsetX:K,markerOffsetY:M,markerOffsetZ:O,markerRotPitch:G,markerRotRoll:ue,markerRotYaw:be,shapes:A,serverMarker:bn(_)}).map(C=>sn(n,{positions:kt(C.positions),normals:kt(C.normals),indices:si(C.indices)})),me=$i(_),!pt){let C=Math.max(1,ae.max[2]-ae.min[2]),T=He(U),H=Math.max(C*.35+fi*T,Ue*.25),W=Ue/Math.tan(Math.PI/8)*1.15+H;Q.distance<W&&(Q.distance=W),pt=!0}}function vn(){if(vt(),R.length){F=R.slice();return}if(N!==2){F=[];return}let d=0;for(let C of A){if(!C.rawPositions)continue;let T=rn(C.rawPositions);T>d&&(d=T)}let _=d>0?d*.15:0,I=[];for(let C of A){if(!C.rawPositions||!C.rawIndices||_>0&&rn(C.rawPositions)<_)continue;let T=Lo(C.rawPositions,C.rawIndices,d);T&&I.push(sn(n,{name:"esp_outline",positions:kt(T.positions),normals:kt(T.normals),indices:si(T.indices)}))}F=I}function It(d){if(!d){N=0,P="none",U=1.5,D=dt,Y="",B=!0,z=!1,q=!1,te="block",K=M=O=0,G=ue=be=0,pt=!1,bt(),R.length?(X=[1,.55,.12],ne=.9,vn()):vt(),he();return}let _=String(d.mode||"fill").toLowerCase();N=_==="fill"?1:_==="outline"?2:_==="bright"?3:_==="rim"?4:0,X=[Math.max(0,Math.min(1,Number(d.r)||0)),Math.max(0,Math.min(1,Number(d.g)||0)),Math.max(0,Math.min(1,Number(d.b)||0))],ne=Math.max(.05,Math.min(1,Number(d.alpha)||.55)),L=Math.max(.15,Math.min(8,Number(d.strength)||1));let I=He(d.markerHeight),C=pi(d.markerGap),T=String(d.markerText||"").toUpperCase().replace(/[^A-Z0-9 ]/g,"").slice(0,16),H=String(d.marker||"none").toLowerCase(),W=Number(d.markerOffsetX),ee=Number(d.markerOffsetY),se=Number(d.markerOffsetZ),oe=Number(d.markerRotPitch),J=Number(d.markerRotRoll),re=Number(d.markerRotYaw),V=Number.isFinite(W)?W:0,Z=Number.isFinite(ee)?ee:0,ie=Number.isFinite(se)?se:0,_e=Number.isFinite(oe)?oe:0,Tn=Number.isFinite(J)?J:0,Ln=Number.isFinite(re)?re:0,Si=I!==U,Ti=C!==D,Li=T!==Y,Mi=H!==P,Fi=V!==K||Z!==M||ie!==O||_e!==G||Tn!==ue||Ln!==be;U=I,D=C,Y=T,B=d.markerSpin!==!1;let Mn=!!d.markerFaceCamera,Ri=Mn!==z;z=Mn,z&&(B=!1);let Fn=!!d.markerCenter,Rn=mi(d.markerFont),Ci=Fn!==q,Pi=Rn!==te;q=Fn,te=Rn,K=V,M=Z,O=ie,G=_e,ue=Tn,be=Ln,N===2||R.length?vn():vt(),P=H,P!=="none"?(Mi||Si||Ti||Li||Fi||Ci||Pi||Ri||x.length===0)&&Bt(P):(pt=!1,bt()),(!B||z||P==="arrow")&&(Ae=0),he(),Ct()}function Ei(d){let _=String(d||"move").toLowerCase();pn=_==="updown"||_==="rotate"?_:"move",ye||(Se=null)}function ki(d){Re=on(null,d),P!=="none"&&Bt(P),he()}function Ai(d){Re=on(d,null),P!=="none"&&Bt(P),he()}function _n(d,_,I,C=Ge){let T=C,H=T[0]*d+T[4]*_+T[8]*I+T[12],W=T[1]*d+T[5]*_+T[9]*I+T[13],ee=T[3]*d+T[7]*_+T[11]*I+T[15];if(!Number.isFinite(ee)||Math.abs(ee)<1e-8)return null;let se=H/ee,oe=W/ee,J=o.getBoundingClientRect();return{x:(se*.5+.5)*J.width+J.left,y:(.5-oe*.5)*J.height+J.top}}function Nt(d,_){if(!ye||P==="none"||!x.length)return!1;let I=De,C=1/0,T=1/0,H=-1/0,W=-1/0,ee=!1;for(let V of x){let Z=V.rawPositions;if(Z)for(let ie=0;ie+2<Z.length;ie+=3){let _e=_n(Z[ie],Z[ie+1],Z[ie+2],I);_e&&(ee=!0,_e.x<C&&(C=_e.x),_e.y<T&&(T=_e.y),_e.x>H&&(H=_e.x),_e.y>W&&(W=_e.y))}}if(!ee){let V=_n(me[0],me[1],me[2],I);if(!V)return!1;let Z=28;return Math.abs(d-V.x)<=Z&&Math.abs(_-V.y)<=Z}let se=14,oe=32,J=H-C,re=W-T;if(J<oe){let V=(C+H)*.5;C=V-oe*.5,H=V+oe*.5}if(re<oe){let V=(T+W)*.5;T=V-oe*.5,W=V+oe*.5}return d>=C-se&&d<=H+se&&_>=T-se&&_<=W+se}function Dt(d,_){if(!ye||P==="none"){o.style.cursor="";return}if(Se){o.style.cursor="grabbing";return}o.style.cursor=Nt(d,_)?"grab":""}function he(){if(et)return;n.viewport(0,0,o.width,o.height),n.clearColor(.08,.075,.07,1),n.clear(n.COLOR_BUFFER_BIT|n.DEPTH_BUFFER_BIT),n.enable(n.DEPTH_TEST),n.depthMask(!0),n.depthFunc(n.LESS),N===1||N===4||x.length||F.length?(n.enable(n.BLEND),n.blendFunc(n.SRC_ALPHA,n.ONE_MINUS_SRC_ALPHA)):n.disable(n.BLEND),n.useProgram(a);let d=an(Q),_=ao(d,Q.center,[0,0,1]),I=oo(Math.PI/4,o.width/Math.max(o.height,1),Math.max(Ue*.01,.01),Q.distance+Ue*8),C=nn(I,_);Ge.set(C),n.uniformMatrix4fv(r,!1,C),n.uniform1f(m,1),n.uniform1i(c,Te?1:0),n.uniform1i(w,ve),n.uniform3fv(h,X),n.uniform1f($,ne),n.uniform1f(k,L),n.uniform3fv(b,d),n.uniform1i(S,0),y&&n.uniform1i(y,0),p&&n.uniform1i(p,1),Ce&&Pe&&(n.activeTexture(n.TEXTURE1),n.bindTexture(n.TEXTURE_2D,Pe));for(let T of A){n.bindVertexArray(T.vao),n.uniform1i(l,Ce&&T.skinned?1:0);let H=N===2||N===4?0:N;n.uniform1i(u,H),n.depthMask(!0),n.depthFunc(n.LESS);let W=T.texture>=0?f[T.texture]:null;!Te&&W?.ready&&H!==1?(n.activeTexture(n.TEXTURE0),n.bindTexture(n.TEXTURE_2D,W.tex),n.uniform1i(s,1)):n.uniform1i(s,0),Te?(n.bindBuffer(n.ELEMENT_ARRAY_BUFFER,T.lines),n.drawElements(n.LINES,T.lineCount,n.UNSIGNED_INT,0)):(n.bindBuffer(n.ELEMENT_ARRAY_BUFFER,T.indices),n.drawElements(n.TRIANGLES,T.indexCount,n.UNSIGNED_INT,0))}if(F.length&&!Te&&(N===2||R.length)){n.disable(n.CULL_FACE),n.disable(n.DEPTH_TEST),n.depthMask(!1),n.enable(n.BLEND),n.blendFunc(n.SRC_ALPHA,n.ONE_MINUS_SRC_ALPHA),n.uniform1i(u,2),n.uniform1i(S,0),n.uniform1i(l,0),n.uniform1i(s,0);for(let T of F)n.bindVertexArray(T.vao),n.bindBuffer(n.ELEMENT_ARRAY_BUFFER,T.indices),n.drawElements(n.TRIANGLES,T.indexCount,n.UNSIGNED_INT,0);n.enable(n.DEPTH_TEST),n.depthMask(!0),n.depthFunc(n.LESS)}if(N===4&&!Te){n.disable(n.CULL_FACE),n.disable(n.DEPTH_TEST),n.depthMask(!1),n.enable(n.BLEND),n.blendFunc(n.SRC_ALPHA,n.ONE),n.uniform1i(u,4),n.uniform1i(S,0),n.uniform1i(s,0);for(let T of A)n.bindVertexArray(T.vao),n.uniform1i(l,Ce&&T.skinned?1:0),n.bindBuffer(n.ELEMENT_ARRAY_BUFFER,T.indices),n.drawElements(n.TRIANGLES,T.indexCount,n.UNSIGNED_INT,0);n.enable(n.DEPTH_TEST),n.depthMask(!0),n.depthFunc(n.LESS),n.blendFunc(n.SRC_ALPHA,n.ONE_MINUS_SRC_ALPHA)}if(x.length&&!Te){n.disable(n.CULL_FACE),n.disable(n.DEPTH_TEST),n.enable(n.BLEND),n.blendFunc(n.SRC_ALPHA,n.ONE_MINUS_SRC_ALPHA),n.uniform1i(S,1),n.uniform1i(l,0),n.uniform1i(s,0);let T=C;if(gi())T=nn(C,xi(d));else if(wt()&&Ae!==0){let H=io(me[0],me[1],Ae);T=nn(C,H)}De.set(T),n.uniformMatrix4fv(r,!1,T);for(let H of x)n.bindVertexArray(H.vao),n.bindBuffer(n.ELEMENT_ARRAY_BUFFER,H.indices),n.drawElements(n.TRIANGLES,H.indexCount,n.UNSIGNED_INT,0);n.uniformMatrix4fv(r,!1,C),n.uniform1i(S,0),n.enable(n.DEPTH_TEST),n.depthMask(!0),n.depthFunc(n.LESS)}else De.set(C);ce&&(n.bindVertexArray(ce.vao),n.uniform1i(l,0),n.uniform1i(s,0),n.uniform1i(c,1),n.uniform1i(u,0),n.uniform1f(m,1),n.bindBuffer(n.ELEMENT_ARRAY_BUFFER,ce.lines),n.drawElements(n.LINES,ce.lineCount,n.UNSIGNED_INT,0),n.uniform1f(m,mn?10:6),n.drawArrays(n.POINTS,0,ce.count)),n.bindVertexArray(null)}i.look?It(i.look):R.length&&It(null);let yn=new ResizeObserver(wn);yn.observe(e);let _t=!1,yt=!1,Ut=0,zt=0;function Ot(){let d=an(Q),_=$e(ct(Q.center,d)),I=$e(Oe(_,[0,0,1])),C=Oe(I,_);return{right:I,up:C}}function it(d,_){let{right:I,up:C}=Ot(),T=Q.distance*.002;Q.center[0]+=(-d*I[0]+_*C[0])*T,Q.center[1]+=(-d*I[1]+_*C[1])*T,Q.center[2]+=(-d*I[2]+_*C[2])*T}function Ht(d,_,I){let C=Math.max(Ue*.05,Math.min(Ue*40,Q.distance*d)),T=C/Q.distance;if(_!=null&&I!=null){let H=o.getBoundingClientRect(),W=(_-H.left)/Math.max(H.width,1)*2-1,ee=1-(I-H.top)/Math.max(H.height,1)*2,{right:se,up:oe}=Ot(),J=Q.distance*Math.tan(Math.PI/8),re=o.width/Math.max(o.height,1),V=1-T;Q.center[0]+=(se[0]*W*J*re+oe[0]*ee*J)*V,Q.center[1]+=(se[1]*W*J*re+oe[1]*ee*J)*V,Q.center[2]+=(se[2]*W*J*re+oe[2]*ee*J)*V}Q.distance=C}let gn=d=>{d.preventDefault(),d.stopPropagation(),_t=!0,yt=d.button===1||d.button===2,Se=null,d.button===0&&ye&&P!=="none"&&Nt(d.clientX,d.clientY)?(Se={tool:pn,shift:!!d.shiftKey},o.style.cursor="grabbing"):d.button===0&&d.shiftKey&&(yt=!0),Ut=d.clientX,zt=d.clientY,o.focus(),o.setPointerCapture&&o.setPointerCapture(d.pointerId)},xn=d=>{if(!_t){Dt(d.clientX,d.clientY);return}let _=d.clientX-Ut,I=d.clientY-zt;if(Ut=d.clientX,zt=d.clientY,Se&&ye&&P!=="none"){let C=an(Q),T=$e(ct(Q.center,C)),H=ct(me,C),W=Math.max(At(H,T),1),ee=o.getBoundingClientRect().height||o.height,se=2*W*Math.tan(Math.PI/8)/Math.max(ee,1),oe=!!d.shiftKey;if(Se.tool==="updown")ye({markerGapDelta:-I*se});else if(Se.tool==="rotate")ye(oe?{markerRotRollDelta:_*.5}:{markerRotYawDelta:_*.5,markerRotPitchDelta:-I*.5});else if(oe){let J=$e(Oe(T,[0,0,1])),re=$e([T[0],T[1],0]);Number.isFinite(J[0])||(J=[1,0,0]),Number.isFinite(re[0])||(re=[0,1,0]),ye({markerOffsetXDelta:(_*J[0]-I*re[0])*se,markerOffsetYDelta:(_*J[1]-I*re[1])*se})}else{let{right:J,up:re}=Ot();ye({markerOffsetXDelta:(_*J[0]-I*re[0])*se,markerOffsetYDelta:(_*J[1]-I*re[1])*se,markerOffsetZDelta:(_*J[2]-I*re[2])*se})}return}yt?it(_,I):(Q.yaw+=_*.01,Q.pitch=Math.max(-1.2,Math.min(1.2,Q.pitch+I*.01))),he()},$n=d=>{_t=!1,yt=!1,Se=null,d&&Number.isFinite(d.clientX)?Dt(d.clientX,d.clientY):o.style.cursor=ye&&P!=="none"?"grab":""},En=d=>{d.preventDefault(),d.stopPropagation(),Ht(d.deltaY>0?1.1:.9,d.clientX,d.clientY),he()},kn=d=>{d.preventDefault(),d.stopPropagation()},An=d=>{if(d.key==="ArrowLeft")it(-24,0);else if(d.key==="ArrowRight")it(24,0);else if(d.key==="ArrowUp")it(0,-24);else if(d.key==="ArrowDown")it(0,24);else if(d.key==="+"||d.key==="=")Ht(.9);else if(d.key==="-"||d.key==="_")Ht(1.1);else return;d.preventDefault(),he()},Wt=d=>{if(typeof i.onDoubleClick=="function"){i.onDoubleClick(d);return}Q.yaw=Be.yaw,Q.pitch=Be.pitch,Q.distance=Be.distance,Q.center=Be.center.slice(),he()},Sn=d=>{_t||Dt(d.clientX,d.clientY)};return o.addEventListener("pointerdown",gn),window.addEventListener("pointermove",xn),window.addEventListener("pointerup",$n),o.addEventListener("pointermove",Sn),o.addEventListener("wheel",En,{passive:!1}),o.addEventListener("contextmenu",kn),o.addEventListener("keydown",An),o.addEventListener("dblclick",Wt),j&&Rt(0),wn(),Ct(),{setWireframe(d){Te=!!d,he()},setLook:It,setTool:Ei,hitMarker:Nt,setServerMarker:ki,setServerMarkers:Ai,reset:Wt,hasAnimation:!!j,getDuration(){return j?j.duration:0},getTime(){return Le},isPlaying(){return xe},isLooping(){return tt},isTrimmed(){return!!j?.trimmed},play(){j&&(!tt&&Le>=j.duration&&(Le=0),xe=!0,Ct())},pause(){xe=!1},toggle(){return j?(xe?this.pause():this.play(),xe):!1},setLoop(d){tt=!!d},seek(d){if(!j)return;let _=Math.max(j.duration,0);Le=Math.min(Math.max(Number(d)||0,0),_),Rt(Le),he()},dispose(){if(et)return;et=!0,xe=!1,ze&&cancelAnimationFrame(ze),ze=0,yn.disconnect(),o.removeEventListener("pointerdown",gn),window.removeEventListener("pointermove",xn),window.removeEventListener("pointerup",$n),o.removeEventListener("pointermove",Sn),o.removeEventListener("wheel",En),o.removeEventListener("contextmenu",kn),o.removeEventListener("keydown",An),o.removeEventListener("dblclick",Wt),bt(),vt(),Pt(R);for(let _ of A)n.deleteBuffer(_.positions),n.deleteBuffer(_.normals),n.deleteBuffer(_.uvs),_.joints&&n.deleteBuffer(_.joints),_.weights&&n.deleteBuffer(_.weights),n.deleteBuffer(_.indices),n.deleteBuffer(_.lines),n.deleteVertexArray(_.vao);ce&&(n.deleteBuffer(ce.positions),n.deleteBuffer(ce.normals),n.deleteBuffer(ce.uvs),n.deleteBuffer(ce.lines),n.deleteVertexArray(ce.vao));for(let _ of f)_.tex&&n.deleteTexture(_.tex);Pe&&n.deleteTexture(Pe),n.deleteProgram(a);let d=n.getExtension("WEBGL_lose_context");d&&d.loseContext(),o.remove()}}}function lo(e){let t=e?.bounds;if(t?.min&&t?.max&&Number.isFinite(t.min[0])&&Number.isFinite(t.max[0]))return{min:t.min.slice(0,3),max:t.max.slice(0,3)};let i=[1/0,1/0,1/0],o=[-1/0,-1/0,-1/0],n=!1;for(let a of e?.shapes||[]){let r=a.positions?Me(a.positions):null;if(!(!r||r.length<3))for(let s=0;s+2<r.length;s+=3)n=!0,i[0]=Math.min(i[0],r[s]),i[1]=Math.min(i[1],r[s+1]),i[2]=Math.min(i[2],r[s+2]),o[0]=Math.max(o[0],r[s]),o[1]=Math.max(o[1],r[s+1]),o[2]=Math.max(o[2],r[s+2])}return n?{min:i,max:o}:{min:[0,0,0],max:[1,1,1]}}function kt(e){let t=new Uint8Array(e.buffer,e.byteOffset,e.byteLength),i="";for(let o=0;o<t.length;o++)i+=String.fromCharCode(t[o]);return btoa(i)}function si(e){let t=new Uint8Array(e.buffer,e.byteOffset,e.byteLength),i="";for(let o=0;o<t.length;o++)i+=String.fromCharCode(t[o]);return btoa(i)}var ri=.5,co=4,ln=1.5,fi=127,uo=38,fo=12,dt=32;function He(e){let t=Number(e);return!Number.isFinite(t)||t<ri?ln:Math.max(ri,Math.min(co,t))}function pi(e){let t=Number(e);return Number.isFinite(t)?Math.max(0,Math.min(512,t)):dt}function on(e,t){let i={};if(e&&typeof e=="object")for(let[o,n]of Object.entries(e))!n||typeof n!="object"||(i[String(o).toLowerCase()]=n);if(t&&typeof t=="object"&&Number.isFinite(Number(t.tx))){let o=String(t.kind||"arrow").toLowerCase();i[o]||(i[o]=t)}return i}function po(e,t,i){let o=(Number(e)||0)*Math.PI/180,n=(Number(t)||0)*Math.PI/180,a=(Number(i)||0)*Math.PI/180,r=Math.cos(a),s=Math.sin(a),c=Math.cos(o),m=Math.sin(o),l=Math.cos(n),p=Math.sin(n);return{R0:r*c,R1:r*m*p-s*l,R2:r*m*l+s*p,R3:s*c,R4:s*m*p+r*l,R5:s*m*l-r*p,R6:-m,R7:c*p,R8:c*l}}function mo(e,t,i,o,n,a){let{R0:r,R1:s,R2:c,R3:m,R4:l,R5:p,R6:w,R7:y,R8:u}=i;for(let h=0;h+2<e.length;h+=3){let $=e[h],k=e[h+1],b=e[h+2];if(e[h]=r*$+s*k+c*b+o,e[h+1]=m*$+l*k+p*b+n,e[h+2]=w*$+y*k+u*b+a,t&&h+2<t.length){let S=t[h],f=t[h+1],g=t[h+2];t[h]=r*S+s*f+c*g,t[h+1]=m*S+l*f+p*g,t[h+2]=w*S+y*f+u*g}}}function ho(e,t,i={}){let o=i.serverMarker,n=Math.max(1,t.max[0]-t.min[0],t.max[1]-t.min[1]),a=Math.max(1,t.max[2]-t.min[2]),r=He(i.markerHeight),s=pi(i.markerGap),c=o&&Number.isFinite(Number(o.gap))?Number(o.gap):dt,m=e==="arrow"||e==="icon"||e==="letter"?s-c:0,l=o&&Number.isFinite(Number(o.topZ))?Number(o.topZ):t.max[2],p=(t.min[0]+t.max[0])*.5,w=(t.min[1]+t.max[1])*.5,y,u;if(e==="beam"){let A=Math.max(2,4*r),x=Math.max(a*3,64);y=new Float32Array([-A,-A,0,A,-A,0,A,A,0,-A,A,0,-A,-A,x,A,-A,x,A,A,x,-A,A,x]),u=new Uint32Array([0,1,2,0,2,3,4,6,5,4,7,6,0,4,5,0,5,1,1,5,6,1,6,2,2,6,7,2,7,3,3,7,4,3,4,0])}else if(e==="arrow"){let A=go(0,0,0,r);y=A.positions,u=A.indices}else if(e==="letter"){let A=_o(i.markerText||"",0,0,0,n,a,r,i.markerFont);y=A.positions,u=A.indices}else{let A=wo(i.shapes||[],0,0,0);if(A)y=A.positions,u=A.indices;else{let x=16*r,F=24*r;y=new Float32Array([-x,0,0,x,0,0,x,0,F,-x,0,F]),u=new Uint32Array([0,1,2,0,2,3])}}let h=yo(y,u),$=Number(i.markerOffsetX)||0,k=Number(i.markerOffsetY)||0,b=Number(i.markerOffsetZ)||0,S,f,g;if(o&&Number.isFinite(Number(o.tx)))S=Number(o.tx),f=Number(o.ty),g=Number(o.tz)+m;else if(e==="beam")S=p,f=w,g=t.min[2];else if(e==="letter"){let A=34*r,x=(t.min[2]+t.max[2])*.5;S=p,f=w,g=x-A*.5+m}else S=p,f=w,g=l+s;let R=po(i.markerRotPitch,i.markerRotRoll,i.markerRotYaw);return mo(y,h,R,S+$,f+k,g+b),[{positions:y,normals:h,indices:u}]}function wo(e,t,i,o){let n=[],a=[];for(let b of e){if(b.skinned||!b.rawPositions||!b.rawIndices)continue;let S=n.length/3,f=b.rawPositions;for(let g=0;g<f.length;g++)n.push(f[g]);for(let g=0;g<b.rawIndices.length;g++)a.push(S+b.rawIndices[g])}if(n.length<9||a.length<3)return null;let r=1/0,s=1/0,c=1/0,m=-1/0,l=-1/0,p=-1/0;for(let b=0;b+2<n.length;b+=3)r=Math.min(r,n[b]),m=Math.max(m,n[b]),s=Math.min(s,n[b+1]),l=Math.max(l,n[b+1]),c=Math.min(c,n[b+2]),p=Math.max(p,n[b+2]);let w=(r+m)*.5,y=(s+l)*.5,u=(c+p)*.5,h=1/3,$=(p-c)*.5*h,k=new Float32Array(n.length);for(let b=0;b+2<n.length;b+=3)k[b]=(n[b]-w)*h+t,k[b+1]=(n[b+1]-y)*h+i,k[b+2]=(n[b+2]-u)*h+$+o;return{positions:k,indices:new Uint32Array(a)}}var bo={0:[[.28,.9,.72,.9],[.28,.9,.16,.78],[.72,.9,.84,.78],[.16,.78,.16,.22],[.84,.78,.84,.22],[.16,.22,.28,.1],[.84,.22,.72,.1],[.28,.1,.72,.1],[.32,.22,.68,.78]],1:[[.5,.1,.5,.9],[.3,.75,.5,.9],[.3,.1,.7,.1]],2:[[.2,.78,.32,.9],[.32,.9,.68,.9],[.68,.9,.8,.78],[.8,.78,.8,.62],[.8,.62,.2,.1],[.2,.1,.84,.1]],3:[[.22,.9,.68,.9],[.68,.9,.8,.78],[.8,.78,.8,.62],[.8,.62,.58,.5],[.4,.5,.58,.5],[.58,.5,.82,.38],[.82,.38,.82,.22],[.82,.22,.68,.1],[.22,.1,.68,.1]],4:[[.15,.9,.15,.5],[.15,.5,.85,.5],[.7,.9,.7,.1]],5:[[.8,.9,.22,.9],[.22,.9,.22,.55],[.22,.55,.62,.55],[.62,.55,.82,.42],[.82,.42,.82,.22],[.82,.22,.68,.1],[.22,.1,.68,.1]],6:[[.78,.9,.32,.9],[.32,.9,.18,.76],[.18,.76,.18,.22],[.18,.22,.3,.1],[.3,.1,.7,.1],[.7,.1,.84,.24],[.84,.24,.84,.42],[.84,.42,.7,.52],[.18,.52,.7,.52]],7:[[.15,.9,.85,.9],[.85,.9,.4,.1]],8:[[.28,.9,.72,.9],[.28,.9,.16,.78],[.72,.9,.84,.78],[.16,.78,.16,.62],[.84,.78,.84,.62],[.16,.62,.32,.5],[.84,.62,.68,.5],[.32,.5,.68,.5],[.32,.5,.16,.38],[.68,.5,.84,.38],[.16,.38,.16,.22],[.84,.38,.84,.22],[.16,.22,.28,.1],[.84,.22,.72,.1],[.28,.1,.72,.1]],9:[[.22,.1,.68,.1],[.68,.1,.82,.24],[.82,.24,.82,.78],[.82,.78,.68,.9],[.32,.9,.68,.9],[.32,.9,.18,.76],[.18,.76,.18,.58],[.18,.58,.32,.48],[.32,.48,.82,.48]],A:[[.15,.1,.5,.9],[.85,.1,.5,.9],[.3,.4,.7,.4]],B:[[.16,.1,.16,.9],[.16,.9,.62,.9],[.62,.9,.76,.78],[.76,.78,.76,.62],[.76,.62,.58,.5],[.16,.5,.58,.5],[.58,.5,.84,.38],[.84,.38,.84,.22],[.84,.22,.68,.1],[.16,.1,.68,.1]],C:[[.82,.78,.68,.9],[.32,.9,.68,.9],[.32,.9,.18,.76],[.18,.76,.18,.24],[.18,.24,.32,.1],[.32,.1,.68,.1],[.68,.1,.82,.22]],D:[[.16,.1,.16,.9],[.16,.9,.58,.9],[.58,.9,.82,.72],[.82,.72,.82,.28],[.82,.28,.58,.1],[.16,.1,.58,.1]],E:[[.2,.1,.2,.9],[.2,.9,.85,.9],[.2,.5,.7,.5],[.2,.1,.85,.1]],F:[[.2,.1,.2,.9],[.2,.9,.85,.9],[.2,.5,.7,.5]],G:[[.82,.78,.68,.9],[.32,.9,.68,.9],[.32,.9,.18,.76],[.18,.76,.18,.24],[.18,.24,.32,.1],[.32,.1,.72,.1],[.72,.1,.84,.24],[.84,.24,.84,.48],[.55,.48,.84,.48]],H:[[.2,.1,.2,.9],[.8,.1,.8,.9],[.2,.5,.8,.5]],I:[[.5,.1,.5,.9],[.25,.9,.75,.9],[.25,.1,.75,.1]],J:[[.4,.9,.78,.9],[.78,.9,.78,.28],[.78,.28,.62,.1],[.38,.1,.62,.1],[.38,.1,.22,.26]],K:[[.2,.1,.2,.9],[.2,.5,.85,.9],[.2,.5,.85,.1]],L:[[.2,.1,.2,.9],[.2,.1,.85,.1]],M:[[.15,.1,.15,.9],[.15,.9,.5,.5],[.5,.5,.85,.9],[.85,.9,.85,.1]],N:[[.2,.1,.2,.9],[.2,.9,.8,.1],[.8,.1,.8,.9]],O:[[.28,.9,.72,.9],[.28,.9,.16,.78],[.72,.9,.84,.78],[.16,.78,.16,.22],[.84,.78,.84,.22],[.16,.22,.28,.1],[.84,.22,.72,.1],[.28,.1,.72,.1]],P:[[.16,.1,.16,.9],[.16,.9,.62,.9],[.62,.9,.78,.78],[.78,.78,.78,.6],[.78,.6,.62,.5],[.16,.5,.62,.5]],Q:[[.28,.9,.72,.9],[.28,.9,.16,.78],[.72,.9,.84,.78],[.16,.78,.16,.24],[.84,.78,.84,.24],[.16,.24,.28,.12],[.84,.24,.72,.12],[.28,.12,.72,.12],[.55,.32,.86,.04]],R:[[.16,.1,.16,.9],[.16,.9,.62,.9],[.62,.9,.78,.78],[.78,.78,.78,.6],[.78,.6,.62,.5],[.16,.5,.62,.5],[.45,.5,.84,.1]],S:[[.8,.78,.66,.9],[.34,.9,.66,.9],[.34,.9,.2,.78],[.2,.78,.2,.62],[.2,.62,.34,.52],[.34,.52,.66,.52],[.66,.52,.8,.4],[.8,.4,.8,.22],[.8,.22,.66,.1],[.2,.1,.66,.1]],T:[[.15,.9,.85,.9],[.5,.9,.5,.1]],U:[[.18,.9,.18,.28],[.18,.28,.32,.1],[.32,.1,.68,.1],[.68,.1,.82,.28],[.82,.28,.82,.9]],V:[[.15,.9,.5,.1],[.85,.9,.5,.1]],W:[[.1,.9,.3,.1],[.3,.1,.5,.5],[.5,.5,.7,.1],[.7,.1,.9,.9]],X:[[.15,.1,.85,.9],[.15,.9,.85,.1]],Y:[[.15,.9,.5,.5],[.85,.9,.5,.5],[.5,.5,.5,.1]],Z:[[.15,.9,.85,.9],[.85,.9,.15,.1],[.15,.1,.85,.1]]};function mi(e){let t=String(e||"").trim().toLowerCase();return t==="rounded"||t==="thin"?t:"block"}function vo(e,t){return e==="thin"?Math.max(.8,t*.07):e==="rounded"?Math.max(1.6,t*.15):Math.max(1.4,t*.13)}function li(e,t,i,o,n,a){if(a<1e-4)return;let r=8,s=e.length/3;e.push(i,o,n);let c=e.length/3;for(let m=0;m<r;m++){let l=m*Math.PI*2/r;e.push(i+Math.cos(l)*a,o,n+Math.sin(l)*a)}for(let m=0;m<r;m++)t.push(s,c+m,c+(m+1)%r)}function _o(e,t,i,o,n,a,r=ln,s="block"){let c=He(r),m=mi(s),l=String(e||"").toUpperCase().replace(/[^A-Z0-9 ]/g,"").slice(0,16).split("");if(!l.length){let f=18*c,g=36*c;return{positions:new Float32Array([t-f,i,o,t+f,i,o,t+f,i,o+g,t-f,i,o+g]),indices:new Uint32Array([0,1,2,0,2,3])}}let p=20*c,w=p*.22,y=34*c,u=vo(m,p),h=l.length*p+Math.max(0,l.length-1)*w,$=t-h*.5,k=[],b=[],S=(f,g,R,A)=>{let x=R-f,F=A-g,N=Math.hypot(x,F)||1,X=u*.35,ne=x/N,L=F/N,P=f-ne*X,U=g-L*X,D=R+ne*X,Y=A+L*X,B=-L*(u*.5),z=ne*(u*.5),q=k.length/3;if(k.push(P-B,i,U-z,P+B,i,U+z,D+B,i,Y+z,D-B,i,Y-z),b.push(q,q+1,q+2,q,q+2,q+3),m==="rounded"){let te=u*.5;li(k,b,f,i,g,te),li(k,b,R,i,A,te)}};for(let f=0;f<l.length;f++){let g=l[f];if(g===" ")continue;let R=bo[g]||[],A=$+f*(p+w);for(let x of R)S(A+x[0]*p,o+x[1]*y,A+x[2]*p,o+x[3]*y)}if(k.length<9){let f=Math.max(12,n*.14),g=Math.max(28,a*.28);return{positions:new Float32Array([t-f,i,o,t+f,i,o,t+f,i,o+g,t-f,i,o+g]),indices:new Uint32Array([0,1,2,0,2,3])}}return{positions:new Float32Array(k),indices:new Uint32Array(b)}}function yo(e,t){let i=new Float32Array(e.length/3*3);for(let o=0;o+2<t.length;o+=3){let n=t[o],a=t[o+1],r=t[o+2],s=e[a*3]-e[n*3],c=e[a*3+1]-e[n*3+1],m=e[a*3+2]-e[n*3+2],l=e[r*3]-e[n*3],p=e[r*3+1]-e[n*3+1],w=e[r*3+2]-e[n*3+2],y=c*w-m*p,u=m*l-s*w,h=s*p-c*l;for(let $ of[n,a,r])i[$*3]+=y,i[$*3+1]+=u,i[$*3+2]+=h}for(let o=0;o<i.length;o+=3){let n=Math.hypot(i[o],i[o+1],i[o+2]);n<1e-6?(i[o]=0,i[o+1]=0,i[o+2]=1):(i[o]/=n,i[o+1]/=n,i[o+2]/=n)}return i}function an(e){let t=Math.cos(e.pitch),i=Math.sin(e.pitch);return[e.center[0]+e.distance*t*Math.sin(e.yaw),e.center[1]+e.distance*t*Math.cos(e.yaw),e.center[2]+e.distance*i]}function sn(e,t){let i=Me(t.positions),o=Math.floor(i.length/3),n=t.normals?Me(t.normals):null;if(!n||n.length<o*3){n=new Float32Array(o*3);for(let g=0;g<o;g++)n[g*3+2]=1}let a=t.uvs?Me(t.uvs):null;(!a||a.length<o*2)&&(a=new Float32Array(o*2));let r=Qi(t.indices),s=Fo(r),c=t.joints?to(t.joints):null,m=t.weights?Me(t.weights):null,l=!!(c&&m&&c.length>=o*4&&m.length>=o*4),p=new Float32Array(o*4),w=new Float32Array(o*4);if(l)for(let g=0;g<o*4;g++)p[g]=c[g],w[g]=m[g];let y=e.createVertexArray();e.bindVertexArray(y);let u=ge(e,e.ARRAY_BUFFER,i);e.enableVertexAttribArray(0),e.vertexAttribPointer(0,3,e.FLOAT,!1,0,0);let h=ge(e,e.ARRAY_BUFFER,n);e.enableVertexAttribArray(1),e.vertexAttribPointer(1,3,e.FLOAT,!1,0,0);let $=ge(e,e.ARRAY_BUFFER,a);e.enableVertexAttribArray(2),e.vertexAttribPointer(2,2,e.FLOAT,!1,0,0);let k=ge(e,e.ARRAY_BUFFER,p);e.enableVertexAttribArray(3),e.vertexAttribPointer(3,4,e.FLOAT,!1,0,0);let b=ge(e,e.ARRAY_BUFFER,w);e.enableVertexAttribArray(4),e.vertexAttribPointer(4,4,e.FLOAT,!1,0,0);let S=ge(e,e.ELEMENT_ARRAY_BUFFER,r),f=ge(e,e.ELEMENT_ARRAY_BUFFER,s);return e.bindVertexArray(null),{name:String(t.name||""),vao:y,positions:u,normals:h,uvs:$,joints:k,weights:b,indices:S,lines:f,indexCount:r.length,lineCount:s.length,texture:Number.isInteger(t.texture)?t.texture:-1,skinned:l,rawPositions:i,rawNormals:n,rawIndices:r,rawJoints:l&&t.joints?t.joints:null,rawWeights:l&&t.weights?t.weights:null}}function ci(e){let t=String(e||"").trim().toLowerCase();return t==="esp_outline"||t==="esp_rim"}function rn(e){if(!e||e.length<3)return 0;let t=1/0,i=1/0,o=1/0,n=-1/0,a=-1/0,r=-1/0,s=Math.floor(e.length/3);for(let c=0;c<s;c++){let m=e[c*3],l=e[c*3+1],p=e[c*3+2];m<t&&(t=m),l<i&&(i=l),p<o&&(o=p),m>n&&(n=m),l>a&&(a=l),p>r&&(r=p)}return Math.max(n-t,a-i,r-o,0)}function go(e,t,i,o=ln){let n=He(o),a=i+35*n,r=i+47*n,s=i+fi*n,c=uo*.5*n,m=9*n,l=fo*.5*n,p=[e,t+l,i,e+c,t+l,a,e+m,t+l,r,e+m,t+l,s,e-m,t+l,s,e-m,t+l,r,e-c,t+l,a,e,t-l,i,e+c,t-l,a,e+m,t-l,r,e+m,t-l,s,e-m,t-l,s,e-m,t-l,r,e-c,t-l,a],w=[0,1,6,2,3,4,2,4,5,1,2,5,1,5,6,7,13,8,9,11,10,9,12,11,8,12,9,8,13,12,0,7,8,0,8,1,1,8,9,1,9,2,2,9,10,2,10,3,3,10,11,3,11,4,4,11,12,4,12,5,5,12,13,5,13,6,6,13,7,6,7,0];return{positions:new Float32Array(p),indices:new Uint32Array(w)}}var xo=.8192,$o=.12,Eo=.05,ko=.08,Ao=.35;function So(e,t){let i=Math.floor(e.length/3),o=new Int32Array(i),n=new Map;for(let a=0;a<i;a++){let r=e[a*3],s=e[a*3+1],c=e[a*3+2],m=Math.floor(r/t),l=Math.floor(s/t),p=Math.floor(c/t),w=-1;e:for(let y=-1;y<=1;y++)for(let u=-1;u<=1;u++)for(let h=-1;h<=1;h++){let $=n.get(`${m+y},${l+u},${p+h}`);if($)for(let k=0;k<$.length;k++){let b=$[k],S=e[b*3]-r,f=e[b*3+1]-s,g=e[b*3+2]-c;if(S*S+f*f+g*g<=t*t){w=b;break e}}}if(w<0){w=a;let y=`${m},${l},${p}`;n.has(y)||n.set(y,[]),n.get(y).push(a)}o[a]=w}return o}function To(e,t,i,o,n){let a=t.length;if(!a)return t;let r=new Int32Array(a),s=new Int32Array(a),c=new Float32Array(a),m=new Float32Array(a),l=new Float32Array(a),p=new Float32Array(a);for(let L=0;L<a;L++){let P=t[L].origA,U=t[L].origB;r[L]=i[P],s[L]=i[U];let D=e[P*3],Y=e[P*3+1],B=e[P*3+2],z=e[U*3],q=e[U*3+1],te=e[U*3+2],K=z-D,M=q-Y,O=te-B,G=Math.hypot(K,M,O);c[L]=G,G>1e-8&&(m[L]=K/G,l[L]=M/G,p[L]=O/G)}let w=new Map,y=(L,P)=>{w.has(L)||w.set(L,[]),w.get(L).push(P)};for(let L=0;L<a;L++)y(r[L],L),y(s[L],L);let u=new Array(a).fill(!1),h=(L,P,U)=>{let D=L,Y=P,B,z,q;for(r[D]===Y?(B=-m[D],z=-l[D],q=-p[D]):(B=m[D],z=l[D],q=p[D]);;){let te=w.get(Y);if(!te)break;let K=-1,M=xo;for(let G of te){if(u[G]||G===D)continue;let ue,be,Ae;if(r[G]===Y)ue=m[G],be=l[G],Ae=p[G];else if(s[G]===Y)ue=-m[G],be=-l[G],Ae=-p[G];else continue;let me=B*ue+z*be+q*Ae;me>=M&&(M=me,K=G)}if(K<0)break;u[K]=!0,U.push(K);let O=r[K]===Y?s[K]:r[K];r[K]===Y?(B=m[K],z=l[K],q=p[K]):(B=-m[K],z=-l[K],q=-p[K]),D=K,Y=O}},$=[];for(let L=0;L<a;L++){if(u[L])continue;let P=[];u[L]=!0,P.push(L),h(L,s[L],P),P.reverse(),h(L,r[L],P);let U=0;for(let D of P)U+=c[D];$.push({segs:P,length:U})}let k=n>.001?n:o,b=Math.max(Math.max(o*$o,k*Eo),1.5),S=Math.max(o*Ao,b),f=Math.max(o*ko,1),g=1/0,R=1/0,A=1/0,x=-1/0,F=-1/0,N=-1/0;for(let L=0;L<e.length/3;L++){let P=e[L*3],U=e[L*3+1],D=e[L*3+2];P<g&&(g=P),P>x&&(x=P),U<R&&(R=U),U>F&&(F=U),D<A&&(A=D),D>N&&(N=D)}let X=L=>{let P=e[L*3],U=e[L*3+1],D=e[L*3+2];return P<=g+f||P>=x-f||U<=R+f||U>=F-f||D<=A+f||D>=N-f},ne=[];for(let L of $)if(!(L.length<b)){if(L.length<S){let P=L.segs[0],U=L.segs[L.segs.length-1];if(![t[P].origA,t[P].origB,t[U].origA,t[U].origB].some(X))continue}for(let P of L.segs)ne.push(t[P])}return ne}function Lo(e,t,i){let o=Math.floor(e.length/3),n=Math.floor(t.length/3);if(o<3||n<1)return null;let a=Math.max(rn(e),1e-6),r=i>.001?i:a,s=Math.min(.6,Math.max(.25,a*.002)),c=s*.25,m=Math.max(a*1e-5,1e-4),l=So(e,m),p=new Float32Array(n*3),w=new Map;for(let b=0;b<n;b++){let S=t[b*3]|0,f=t[b*3+1]|0,g=t[b*3+2]|0;if(S<0||f<0||g<0||S>=o||f>=o||g>=o)continue;let R=e[S*3],A=e[S*3+1],x=e[S*3+2],F=e[f*3],N=e[f*3+1],X=e[f*3+2],ne=e[g*3],L=e[g*3+1],P=e[g*3+2],U=(N-A)*(P-x)-(X-x)*(L-A),D=(X-x)*(ne-R)-(F-R)*(P-x),Y=(F-R)*(L-A)-(N-A)*(ne-R),B=Math.hypot(U,D,Y);B>1e-12&&(U/=B,D/=B,Y/=B),p[b*3]=U,p[b*3+1]=D,p[b*3+2]=Y;let z=(q,te,K,M)=>{if(q===te)return;let O=q<te?q:te,G=q<te?te:q,ue=`${O},${G}`,be=w.get(ue);be?be.face1<0&&(be.face1=b):w.set(ue,{face0:b,face1:-1,origA:q<te?K:M,origB:q<te?M:K})};z(l[S],l[f],S,f),z(l[f],l[g],f,g),z(l[g],l[S],g,S)}let y=[];for(let b of w.values()){if(b.face0<0)continue;if(b.face1<0){y.push(b);continue}let S=p[b.face0*3]*p[b.face1*3]+p[b.face0*3+1]*p[b.face1*3+1]+p[b.face0*3+2]*p[b.face1*3+2];Math.abs(S)<.5&&y.push(b)}let u=To(e,y,l,a,r);if(!u.length)return null;let h=[],$=[],k=[];for(let b of u)for(let S of[b.face0,b.face1]){if(S<0)continue;let f=p[S*3],g=p[S*3+1],R=p[S*3+2],A=e[b.origA*3],x=e[b.origA*3+1],F=e[b.origA*3+2],N=e[b.origB*3],X=e[b.origB*3+1],ne=e[b.origB*3+2],L=N-A,P=X-x,U=ne-F,D=Math.hypot(L,P,U);if(D<1e-8)continue;L/=D,P/=D,U/=D;let Y=g*U-R*P,B=R*L-f*U,z=f*P-g*L,q=Math.hypot(Y,B,z);if(q<1e-8)continue;Y=Y/q*s,B=B/q*s,z=z/q*s;let te=f*c,K=g*c,M=R*c,O=h.length/3,G=[[A-Y+te,x-B+K,F-z+M],[A+Y+te,x+B+K,F+z+M],[N+Y+te,X+B+K,ne+z+M],[N-Y+te,X-B+K,ne-z+M]];for(let ue of G)h.push(ue[0],ue[1],ue[2]),$.push(f,g,R);k.push(O,O+1,O+2,O,O+2,O+3)}return k.length<6?null:{positions:new Float32Array(h),normals:new Float32Array($),indices:new Uint32Array(k)}}function Mo(e,t,{dynamic:i=!1}={}){let o=Me(t.positions),n=eo(t.parents),a=Math.floor(o.length/3),r=[];for(let f=0;f<a&&f<n.length;f++){let g=n[f];g>=0&&g<a&&g!==f&&r.push(f,g)}let s=0;for(let f=0;f<a;f++)s=Math.max(s,Math.abs(o[f*3]),Math.abs(o[f*3+1]),Math.abs(o[f*3+2]));let c=Math.max(.25,s*.15),m=[],l=a;for(let f=0;f<a;f++){let g=f<n.length?n[f]:-1;if(g>=0&&g<a&&g!==f)continue;let R=o[f*3],A=o[f*3+1],x=o[f*3+2];m.push(R+c,A,x),r.push(f,l++),m.push(R,A+c,x),r.push(f,l++),m.push(R,A,x+c),r.push(f,l++)}let p=a+m.length/3,w=new Float32Array(p*3);w.set(o),m.length&&w.set(m,a*3);let y=new Float32Array(p*3);for(let f=0;f<p;f++)y[f*3+2]=1;let u=new Uint32Array(r),h=e.createVertexArray();e.bindVertexArray(h);let $=ge(e,e.ARRAY_BUFFER,w,i?e.DYNAMIC_DRAW:e.STATIC_DRAW);e.enableVertexAttribArray(0),e.vertexAttribPointer(0,3,e.FLOAT,!1,0,0);let k=ge(e,e.ARRAY_BUFFER,y);e.enableVertexAttribArray(1),e.vertexAttribPointer(1,3,e.FLOAT,!1,0,0);let b=ge(e,e.ARRAY_BUFFER,new Float32Array(p*2));e.enableVertexAttribArray(2),e.vertexAttribPointer(2,2,e.FLOAT,!1,0,0);let S=ge(e,e.ELEMENT_ARRAY_BUFFER,u);return e.bindVertexArray(null),{vao:h,positions:$,normals:k,uvs:b,lines:S,lineCount:u.length,count:a}}function Fo(e){let t=new Uint32Array(e.length*2),i=0;for(let o=0;o+2<e.length;o+=3){let n=e[o],a=e[o+1],r=e[o+2];t[i++]=n,t[i++]=a,t[i++]=a,t[i++]=r,t[i++]=r,t[i++]=n}return t}function ge(e,t,i,o=e.STATIC_DRAW){let n=e.createBuffer();return e.bindBuffer(t,n),e.bufferData(t,i,o),n}function Ro(e,t,i){let o=new Image;o.onload=()=>{let n=e.createTexture();e.bindTexture(e.TEXTURE_2D,n),e.pixelStorei(e.UNPACK_FLIP_Y_WEBGL,0),e.texImage2D(e.TEXTURE_2D,0,e.RGBA,e.RGBA,e.UNSIGNED_BYTE,o),e.texParameteri(e.TEXTURE_2D,e.TEXTURE_MIN_FILTER,e.LINEAR_MIPMAP_LINEAR),e.texParameteri(e.TEXTURE_2D,e.TEXTURE_MAG_FILTER,e.LINEAR),e.texParameteri(e.TEXTURE_2D,e.TEXTURE_WRAP_S,e.REPEAT),e.texParameteri(e.TEXTURE_2D,e.TEXTURE_WRAP_T,e.REPEAT),e.generateMipmap(e.TEXTURE_2D),t.tex=n,t.ready=!0,i()},o.src=t.url}function Co(e,t,i){let o=e.createProgram(),n=di(e,e.VERTEX_SHADER,t),a=di(e,e.FRAGMENT_SHADER,i);return e.attachShader(o,n),e.attachShader(o,a),e.linkProgram(o),e.deleteShader(n),e.deleteShader(a),o}function di(e,t,i){let o=e.createShader(t);return e.shaderSource(o,i),e.compileShader(o),o}Bn();window._t=(e,...t)=>Ie.t(e,...t);window.translator=Ie;window.app={realData:{managerSettings:{}}};var Ne=e=>window.chrome?.webview?.postMessage(e),Tt=null,le=null,cn=0,ke=null,Fe=null,Ze=!1,qe=null,Ee=null,Ke=null,We=!1,ft=!1,Lt=!1,Je=null;function Mt(e,t){let i=document.getElementById("preview-popout-toast");!i||!t||(i.textContent=t,i.className=`logs-popout-toast ${e||"info"}`,i.hidden=!1,requestAnimationFrame(()=>i.classList.add("visible")),clearTimeout(Mt._timer),Mt._timer=setTimeout(()=>{i.classList.remove("visible"),setTimeout(()=>{i.hidden=!0},200)},3200))}function fn(e=window._t("bundle_preview_unsaved_confirm")){return window.appConfirm({title:window._t("bundle_preview_unsaved"),message:e,okText:window._t("bundle_preview_discard"),cancelText:window._t("cancel"),danger:!0})}async function hi(e){let t=await fetch(`https://f76manager.app/locales/${e}.json`);if(!t.ok)throw new Error(`HTTP ${t.status}`);return t.json()}async function Po(){try{Ie.loadedLanguages["en-US"]=await hi("en-US"),Ie.currentLanguage="en-US";let e=new URLSearchParams(window.location.search||"").get("lang")||"";if((!e||e==="auto")&&(e=Ie.detectLanguage()||"en-US"),e!=="en-US")try{Ie.loadedLanguages[e]=await hi(e),Ie.currentLanguage=e}catch(t){console.warn("[PREVIEW-POPOUT] selected locale load failed, using en-US",t)}}catch(e){console.warn("[PREVIEW-POPOUT] locale load failed",e)}}function Bo(e){let t=(e.themeId||"").trim()||"fallout",i=typeof e.css=="string"?e.css:"";typeof e.uiAnimations=="boolean"&&document.body.classList.toggle("no-animations",e.uiAnimations===!1),Tt&&Tt!==t&&document.getElementById(`user-theme-${Tt}`)?.remove(),document.documentElement.dataset.theme=t,Tt=t;let o=`user-theme-${t}`,n=document.getElementById(o);i?(n||(n=document.createElement("style"),n.id=o),document.head.appendChild(n),n.textContent=i):n&&n.remove()}function bi(e,t){let i=window.app.realData.managerSettings;e!=null&&(i.configEditorFontSize=e),t!=null&&(i.configEditorFontFamily=t)}function vi(){Ee!=null&&(cancelAnimationFrame(Ee),Ee=null),Ke&&(Ke.abort(),Ke=null)}function Io(){ke?.destroy(),ke=null,Fe?.dispose(),Fe=null,vi(),qe&&(qe.abort(),qe=null)}function Qe(e){Io();let t=document.getElementById("preview-popout-root");if(t.innerHTML=`<div class="preview-popout">${e}</div>`,window.lucide)try{window.lucide.createIcons({nodes:[t]})}catch{}return t}function dn(e){return`
        <div class="ba2-preview-header">
            <div class="ba2-preview-name">${v(le?.name||"")}</div>
            ${e?`<div class="ba2-preview-meta">${v(e)}</div>`:""}
        </div>`}function un(e){Fe?.dispose?.(),Fe=null;let t={previewPath:le?.name,_meshModelVisible:We,_meshModelLoading:ft},i=Qe(je.renderMeshPreview(t,e)),o=i.querySelector("#ba2-mesh-stage"),n=e.mesh;if(o&&n){let c=We&&Array.isArray(n.shapes)&&n.shapes.length>0?{...n,bones:null}:{...n,shapes:[],textures:[],vertexCount:0,triangleCount:0};Fe=ui(o,c)}let a=i.querySelector("#btn-mesh-wire");a&&(a.classList.toggle("ba2-preview-mesh-tool--on",Ze),Ze&&Fe?.setWireframe(!0),a.onclick=()=>{Ze=!Ze,a.classList.toggle("ba2-preview-mesh-tool--on",Ze),Fe?.setWireframe(Ze)});let r=i.querySelector("#btn-mesh-model");if(r&&(r.onclick=()=>{if(ft)return;let s=Array.isArray(Je?.mesh?.shapes)&&Je.mesh.shapes.length>0;if(We&&s){We=!1,un(Je);return}if(s){We=!0,un(Je);return}ft=!0,r.disabled=!0,r.textContent=window._t("preview_hkx_model_loading"),Ft({model:!0,quiet:!0})}),i.querySelector("#btn-mesh-reset")?.addEventListener("click",()=>Fe?.reset()),zo(i,Fe),window.lucide)try{window.lucide.createIcons({nodes:[i]})}catch{}}function Ft({model:e=!1,quiet:t=!1}={}){if(!le)return;cn+=1,Lt=!!e,t||(We=!1,ft=!1,Je=null,Qe(`${dn("")}<div class="ba2-preview-empty">${v(window._t("preview_loading"))}</div>`));let i={type:"BUNDLE_PREVIEW_FILE",source:le.source,mode:le.mode,path:le.path,requestId:cn};Lt&&(i.model=!0),Ne(i)}var de={previewSwfTab:"pictures",previewSwfScriptIndex:0,previewSwfImageZoom:null,previewPath:"",previewResult:null};function No(e){e.querySelectorAll("[data-swf-tab]").forEach(o=>{o.onclick=()=>{de.previewSwfTab=o.dataset.swfTab||"pictures",de.previewSwfImageZoom=null,ut(de.previewResult)}}),e.querySelectorAll("[data-swf-image]").forEach(o=>{o.onclick=()=>{let n=o.dataset.swfImage;de.previewSwfImageZoom=n==="stage"?"stage":Number(n),ut(de.previewResult)}});let t=e.querySelector("#btn-preview-swf-back");t&&(t.onclick=()=>{de.previewSwfImageZoom=null,ut(de.previewResult)});let i=e.querySelector("#ba2-swf-script-select");i&&(i.onchange=()=>{de.previewSwfScriptIndex=Number(i.value)||0,ut(de.previewResult)})}function Do(e,t){vi();let i=t?.swf||{},o=Array.isArray(i.stageFrames)?i.stageFrames.filter(Boolean):[],n=e.querySelector("#ba2-swf-stage-img"),a=e.querySelector("#ba2-mesh-anim");if(!n||!a||o.length<2||de.previewSwfImageZoom!=="stage")return;let r=Math.max(1,Number(i.fps)||12),s=o.length/r,c=e.querySelector("#ba2-mesh-anim-play"),m=e.querySelector("#ba2-mesh-anim-icon-play"),l=e.querySelector("#ba2-mesh-anim-icon-pause"),p=e.querySelector("#ba2-mesh-anim-seek"),w=e.querySelector("#ba2-mesh-anim-time"),y=e.querySelector("#ba2-mesh-anim-loop"),u=0,h=!0,$=!0,k=performance.now(),b=0,S=x=>{let F=Math.max(0,Math.floor(x||0));return`${Math.floor(F/60)}:${String(F%60).padStart(2,"0")}`},f=()=>{let x=o[u];x&&n.getAttribute("src")!==x&&(n.src=x);let F=u/r,N=s>0?Math.min(100,Math.max(0,F/s*100)):0;p&&(p.value=String(Math.round(N*10)),p.style.setProperty("--value",`${N}%`)),w&&(w.textContent=`${S(F)} / ${S(s)}`)},g=()=>{if(m&&(m.hidden=h),l&&(l.hidden=!h),c){let x=window._t(h?"preview_audio_pause":"preview_audio_play");c.title=window._t("preview_shortcut_space",x),c.setAttribute("aria-label",x)}},R=()=>{if(Ee!=null)return;k=performance.now();let x=()=>{if(!h){Ee=null;return}let F=performance.now();b+=F-k,k=F;let N=1e3/r,X=!1;for(;b>=N&&(b-=N,u+=1,u>=o.length&&($?u=0:(u=o.length-1,h=!1,g())),X=!0,!!h););X&&f(),Ee=h?requestAnimationFrame(x):null};Ee=requestAnimationFrame(x)},A=()=>{h=!h,g(),h?(b=0,R()):Ee!=null&&(cancelAnimationFrame(Ee),Ee=null)};c&&(c.onclick=()=>A()),y&&(y.onclick=()=>{$=!$,y.classList.toggle("ba2-audio-icon-btn--on",$),y.setAttribute("aria-pressed",$?"true":"false")}),p&&(p.oninput=()=>{let x=Number(p.value)/1e3;u=Math.min(o.length-1,Math.max(0,Math.floor(x*o.length))),b=0,f()}),Ke&&Ke.abort(),Ke=new AbortController,document.addEventListener("keydown",x=>{if(x.code!=="Space"||x.ctrlKey||x.metaKey||x.altKey||x.shiftKey)return;let F=x.target;F&&typeof F.closest=="function"&&F.closest("input, textarea, select, [contenteditable], button")||e.querySelector("#ba2-mesh-anim")&&(x.preventDefault(),A())},{signal:Ke.signal}),f(),g(),R()}function ut(e){de.previewResult=e,de.previewPath=le?.path||le?.name||"";let t=je.renderSwfPreview(de,e),i=Qe(t);No(i),Do(i,e)}function Uo(e){if(e.kind==="text"){let o=Qe(Et({idPrefix:"popout-text-font",name:le.name,meta:je.formatBa2Size(e.size),text:e.text,truncated:e.truncated,showPopout:!1}));ke=Hn(o,{idPrefix:"popout-text-font",target:le,post:Ne,confirm:n=>fn(n),onDirtyChange:n=>Ne({type:"PREVIEW_POPOUT_DIRTY",dirty:n}),onStatus:Mt});return}if(e.kind==="mesh"){Je=e,Lt&&(ft=!1,Lt=!1,We=Array.isArray(e.mesh?.shapes)&&e.mesh.shapes.length>0),un(e);return}if(e.kind==="image"&&e.dataUrl){let o=[];e.width&&e.height&&o.push(`${e.width}\xD7${e.height}`),e.format&&o.push(e.format),e.size&&o.push(je.formatBa2Size(e.size)),Qe(`${dn(o.join(" \xB7 "))}<div class="ba2-preview-stage"><img alt="" src="${E(e.dataUrl)}"></div>`);return}if(e.kind==="swf"){de.previewSwfTab="pictures",de.previewSwfScriptIndex=0,de.previewSwfImageZoom=null,ut(e);return}let t=e.kind==="none"?je.previewNoneMessage(e.error):window._t("bundle_preview_popout_only_main"),i=e.format?e.format:"";Qe(`${dn(i)}<div class="ba2-preview-empty">${v(t)}</div>`)}function zo(e,t){if(!t?.hasAnimation||!e)return;let i=e.querySelector("#ba2-mesh-anim-play"),o=e.querySelector("#ba2-mesh-anim-icon-play"),n=e.querySelector("#ba2-mesh-anim-icon-pause"),a=e.querySelector("#ba2-mesh-anim-seek"),r=e.querySelector("#ba2-mesh-anim-time"),s=e.querySelector("#ba2-mesh-anim-loop"),c=t.getDuration(),m=u=>{let h=Math.max(0,Math.floor(u||0));return`${Math.floor(h/60)}:${String(h%60).padStart(2,"0")}`},l=()=>{let u=t.isPlaying();if(o&&(o.hidden=u),n&&(n.hidden=!u),i){let h=window._t(u?"preview_audio_pause":"preview_audio_play");i.title=window._t("preview_shortcut_space",h),i.setAttribute("aria-label",h)}},p=()=>{let u=t.getTime(),h=c>0?Math.min(100,Math.max(0,u/c*100)):0;a&&(a.value=String(Math.round(h*10)),a.style.setProperty("--value",`${h}%`)),r&&(r.textContent=`${m(u)} / ${m(c)}`)},w=0,y=()=>{if(w)return;let u=()=>{p(),w=t.isPlaying()?requestAnimationFrame(u):0};w=requestAnimationFrame(u)};i&&(i.onclick=()=>{t.toggle(),l(),t.isPlaying()&&y()}),s&&(s.onclick=()=>{let u=!t.isLooping();t.setLoop(u),s.classList.toggle("ba2-audio-icon-btn--on",u),s.setAttribute("aria-pressed",u?"true":"false")}),a&&(a.oninput=()=>{t.seek(Number(a.value)/1e3*c),p()}),qe&&qe.abort(),qe=new AbortController,document.addEventListener("keydown",u=>{if(u.code!=="Space"||u.ctrlKey||u.metaKey||u.altKey||u.shiftKey)return;let h=u.target;h&&typeof h.closest=="function"&&h.closest("input, textarea, select, [contenteditable], button")||e.querySelector("#ba2-mesh-anim")&&(u.preventDefault(),t.toggle(),l(),t.isPlaying()&&y())},{signal:qe.signal}),l(),p(),t.isPlaying()&&y()}async function Oo(e){if(ke?.isDirty()){if(!await fn())return;Ne({type:"PREVIEW_POPOUT_DIRTY",dirty:!1})}bi(e.fontSize,e.fontFamily),le=e.target,document.title=`F76 Manager \u2014 ${le?.name||""}`,Ft()}function Ho(e){let t=ke?.handleMessage(e);if(e.type!=="BUNDLE_TEXT_EDIT_SAVED"||!le||!(String(e.path||"").toLowerCase()===String(le.entryPath||"").replace(/\\/g,"/").replace(/^\/+/,"").toLowerCase())||e.archive!==le.archive)return;let o=Math.max(e.source.lastIndexOf("\\"),e.source.lastIndexOf("/"));le={...le,source:e.source.slice(0,o),mode:"folder",path:e.source.slice(o+1)},t?(Ne({type:"PREVIEW_POPOUT_DIRTY",dirty:!1}),Mt("success",window._t("bundle_preview_saved",le.name))):ke?.isDirty()||Ft()}async function Wo(){if(ke?.isDirty()){if(!await fn())return;Ne({type:"PREVIEW_POPOUT_DIRTY",dirty:!1})}Ne({type:"PREVIEW_POPOUT_CLOSE_CONFIRMED"})}async function wi(){await Po(),window.chrome?.webview?.addEventListener("message",e=>{let t=e.data;if(!(!t||typeof t!="object"))switch(t.type){case"THEME_SYNC":Bo(t);break;case"PREVIEW_POPOUT_SHOW":Oo(t);break;case"PREVIEW_POPOUT_CLOSE_REQUEST":Wo();break;case"BUNDLE_FILE_PREVIEW":Number(t.requestId)===cn&&Uo(t);break;case"BUNDLE_PREVIEW_SOURCE_CHANGED":if(!le||ke?.isDirty()||String(le.mode||"").toLowerCase()!=="folder")break;{let i=String(t.path||"").replace(/\\/g,"/").replace(/^\/+/,"").toLowerCase(),o=String(le.path||"").replace(/\\/g,"/").replace(/^\/+/,"").toLowerCase();i&&i===o&&Ft()}break;case"BUNDLE_TEXT_EDIT_CONTENT":ke?.handleMessage(t);break;case"BUNDLE_TEXT_EDIT_SAVED":case"BUNDLE_TEXT_EDIT_SAVE_FAILED":Ho(t);break;case"CONFIG_EDITOR_FONT_CHANGED":bi(t.fontSize,t.fontFamily),ke?.applyFont({size:t.fontSize,family:t.fontFamily});break}}),Ne({type:"PREVIEW_POPOUT_READY"})}document.readyState==="loading"?document.addEventListener("DOMContentLoaded",wi):wi();})();

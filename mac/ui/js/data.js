/* Two samples.
   Hub.SAMPLE is what the UI shows when no shell answers: the real Mac apps, with the values
   the engine reads from their GitHub Releases. Hub.SAMPLE_WIN is the Windows catalog from the
   approved walkthrough; it is used only by ?mock=1, which exists so a frame can be rendered and
   compared with the approved stills. The app never invents an app: the engine replaces all of
   this through state.changed. */
window.Hub = window.Hub || {};

Hub.SAMPLE = {
  apps: [
    { id:'fcp-archiver', name:'FCP Archiver', name_ar:'FCP Archiver', bundle:'FCP Archiver.app',
      repo:'magdy111/FCP-Archiver', inst:'1.0.1', latest:'1.1', onDisk:true, update:true, backups:['1.0'],
      size:'3.1 MB', published:'Dec 2, 2026',
      desc:'Archive Final Cut Pro libraries and projects to free up disk space.',
      desc_ar:'أرشفة مكتبات Final Cut Pro ومشاريعها لتحرير مساحة على القرص.',
      icon:'img/fcp-archiver-256.png', card:'img/fcp-archiver-card.png', hero:'img/fcp-archiver-hero.png',
      shots:['img/fcp-archiver-1-archive.png','img/fcp-archiver-2-light.png'],
      notes_en:['Install DMG: open FCP-Archiver-1.1.dmg and drag FCP Archiver onto the Applications folder. The zip stays for in-app updates.',
                'Name your archive, a packed .dmg gets its own Finder icon, automatic update check, What\'s new, About page in the sidebar, richer Final Cut panel with Cancel and two buttons.'],
      notes_ar:['تنزيل الـDMG: افتح FCP-Archiver-1.1.dmg واسحب FCP Archiver إلى مجلد التطبيقات. يبقى ملف الـzip لتحديثات التطبيق.'],
      history:[['1.1','Dec 2, 2026'],['1.0.1','Dec 2, 2026'],['1.0','Dec 2, 2026']] },
    { id:'matbo-hub', name:'MatboHub', name_ar:'MatboHub', bundle:'MatboHub.app',
      repo:'magdy111/MatboHub', inst:'0.2.0', latest:'0.2.0', onDisk:true, update:false, backups:[],
      size:'', published:'',
      desc:'The Hub itself: installs and updates the apps.',
      desc_ar:'الهب نفسه: يثبّت التطبيقات ويحدّثها.',
      icon:'img/matbohub-256.png', card:'img/matbohub-card.png', hero:'img/matbohub-hero.png',
      shots:['img/matbohub-hero.png'], notes_en:[], notes_ar:[], history:[['0.2.0','Dec 7, 2026']] }
  ],
  hub: { inst:'0.2.0', latest:'0.2.0' },
  hardware: { os:'26.7.3 (25G85)', machine:'Mac Pro · Ryzen 5 3600', memory:'16 GB', graphics:'RTX 3050 8 GB', hub:'0.2.0' }
};

Hub.SAMPLE_WIN = {
  apps: [
    { id:'transfer', name:'Transfer', name_ar:'الناقل', inst:'1.0.7', latest:'1.0.9',
      icon:'img/transfer-256.png', card:'img/transfer-card.png', hero:'img/transfer-hero.png',
      update:true, size:'121 MB', published:'Dec 6, 2026', repo:'magdy111/MatboHub',
      notes_ar:['الإصدار 1.0.8 لم يُضف إلى الفهرس قط: توقفت خطوة إصداره قبل الوصول إلى ذلك. الإصدار 1.0.9 يحمل التغيير نفسه، فالانتقال يكون مباشرة من 1.0.7.',
                'لم يعد انقطاع قرص المصدر يُفشل الملفات واحدًا بعد الآخر. تظهر بطاقة واحدة للمصدر المنقطع، وينتظر النقل عودة القرص، ثم يكمل من البايتات التي نُسخت. أما الملفات على الأقراص الأخرى فيستمر نقلها خلال ذلك.'],
      notes_en:['Version 1.0.8 was never added to the catalog: its release step stopped before it got there. 1.0.9 is the same change, so go straight from 1.0.7.',
                'A source drive that goes away no longer fails every file one by one. The copy shows a single card for the offline source, waits for the drive to come back, and carries on from the bytes already copied. Files on other drives keep copying meanwhile.'],
      shots:['img/transfer-1-main-c.png','img/transfer-2-failures-c.png'], history:[['1.0.9','Dec 6, 2026','downloaded'],['1.0.7','Dec 5, 2026','installed']] },
    { id:'project-archiver', name:'Project Archiver', name_ar:'أرشيف المشاريع', inst:'0.2.6', latest:'0.2.8',
      icon:'img/project-archiver-256.png', card:'img/project-archiver-card.png', hero:'img/project-archiver-hero.png',
      update:true, size:'119 MB', published:'Dec 6, 2026', repo:'magdy111/MatboHub',
      notes_ar:['أصبح الأرشيف يتحقّق من الملفات بعد فكّه بدلًا من الاعتماد على الحجم وحده.'],
      notes_en:['The archive now verifies the files after unpacking instead of trusting the size alone.'],
      shots:['img/project-archiver-1-scan.png','img/project-archiver-2-after-effects.png'], history:[['0.2.8','Dec 6, 2026','downloaded'],['0.2.6','Dec 5, 2026','installed']] },
    { id:'video-assets', name:'Video Assets', name_ar:'Video Assets', inst:'0.1.6', latest:'0.1.6',
      icon:'img/video-assets-256.png', card:'img/video-assets-card.png', hero:'img/video-assets-hero.png',
      update:false, size:'12 MB', published:'Dec 5, 2026', repo:'magdy111/MatboHub',
      notes_ar:['إصلاح تراكب البطاقات عند تصغير النافذة.'], notes_en:['Fixes cards overlapping when the window is made small.'],
      shots:['img/video-assets-1-scene.png','img/video-assets-3-notes.png'], history:[['0.1.6','Dec 5, 2026','installed']] },
    { id:'matbo-hub', name:'MatboHub', name_ar:'MatboHub', inst:'0.1.60', latest:'0.1.60',
      icon:'img/matbohub-256.png', card:'img/matbohub-card.png', hero:'img/matbohub-hero.png',
      update:false, size:'13 MB', published:'Dec 5, 2026', repo:'magdy111/MatboHub',
      notes_ar:['بطاقات جديدة، وتنزيل من البطاقة مباشرة.'], notes_en:['New cards, and download straight from the card.'],
      shots:['img/matbohub-hero.png','img/matbohub-card.png'], history:[['0.1.60','Dec 5, 2026','installed']] }
  ],
  hardware: { os:'26.7.3 (25G85)', machine:'Mac Pro · Ryzen 5 3600', memory:'16 GB', graphics:'RTX 3050 8 GB', hub:'0.1.60 · Transfer 1.0.9' }
};

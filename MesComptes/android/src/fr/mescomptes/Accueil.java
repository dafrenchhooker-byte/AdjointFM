package fr.mescomptes;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.DialogInterface;
import android.content.Intent;
import android.content.SharedPreferences;
import android.net.Uri;
import android.net.http.SslCertificate;
import android.net.http.SslError;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.webkit.CookieManager;
import android.webkit.SslErrorHandler;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.List;

/**
 * Affiche l'application du PC par le wifi. Le certificat du PC est retenu à la première connexion,
 * après comparaison de son empreinte ; ensuite, seul ce certificat est accepté.
 */
public class Accueil extends Activity {
    private static final int CHOIX_FICHIER = 1;

    private SharedPreferences reglages;
    private WebView page;
    private ValueCallback<Uri[]> fichierAttendu;
    private final List<SslErrorHandler> enAttente = new ArrayList<SslErrorHandler>();

    @Override
    protected void onCreate(Bundle etat) {
        super.onCreate(etat);
        reglages = getSharedPreferences("pc", MODE_PRIVATE);
        if (reglages.getString("adresse", "").isEmpty()) demanderAdresse("");
        else ouvrir();
    }

    private void demanderAdresse(String message) {
        fermerPage();
        LinearLayout ecran = new LinearLayout(this);
        ecran.setOrientation(LinearLayout.VERTICAL);
        ecran.setGravity(Gravity.CENTER);
        ecran.setFitsSystemWindows(true);
        int marge = (int) (24 * getResources().getDisplayMetrics().density);
        ecran.setPadding(marge, marge, marge, marge);

        TextView texte = new TextView(this);
        texte.setText((message.isEmpty() ? "" : message + "\n\n")
                + "Sur le PC, ouvre Mes Comptes puis « Téléphones ».\nTape ici l'adresse affichée.");
        texte.setTextSize(17);
        texte.setGravity(Gravity.CENTER);

        final EditText champ = new EditText(this);
        champ.setHint("192.168.1.20:5443");
        champ.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        champ.setGravity(Gravity.CENTER);
        champ.setText(reglages.getString("adresse", ""));

        Button bouton = new Button(this);
        bouton.setText("Se connecter");
        bouton.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) {
                String adresse = champ.getText().toString().trim().replace("https://", "").replace("/", "").replace(" ", "");
                if (!adresse.matches("(\\d{1,3}\\.){3}\\d{1,3}(:\\d{1,5})?")) {
                    champ.setError("Exemple : 192.168.1.20:5443");
                    return;
                }
                if (!adresse.contains(":")) adresse += ":5443";
                reglages.edit().putString("adresse", adresse).apply();
                ouvrir();
            }
        });

        ecran.addView(texte);
        ecran.addView(champ);
        ecran.addView(bouton);
        setContentView(ecran);
    }

    private void ouvrir() {
        fermerPage();
        final String adresse = reglages.getString("adresse", "");
        page = new WebView(this);
        page.setFitsSystemWindows(true);
        WebSettings s = page.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setAllowFileAccess(false);

        page.setWebViewClient(new WebViewClient() {
            @Override
            public void onReceivedSslError(WebView v, SslErrorHandler suite, SslError erreur) {
                verifier(adresse, suite, erreur);
            }

            // Pas de @Override : cette signature (Android 7) n'existe pas dans le SDK 23 utilisé pour compiler.
            public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest requete) {
                // On ne quitte jamais l'application du PC.
                return !adresse.equals(requete.getUrl().getEncodedAuthority());
            }

            @Override
            public void onReceivedError(WebView v, WebResourceRequest requete, WebResourceError erreur) {
                if (requete.isForMainFrame() && v == page)
                    demanderAdresse("PC introuvable. Vérifie que Mes Comptes est ouvert et que le téléphone est sur le même wifi.");
            }
        });
        page.setWebChromeClient(new WebChromeClient() {
            @Override
            public boolean onShowFileChooser(WebView v, ValueCallback<Uri[]> retour, FileChooserParams params) {
                if (fichierAttendu != null) fichierAttendu.onReceiveValue(null);
                fichierAttendu = retour;
                Intent choix = new Intent(Intent.ACTION_GET_CONTENT);
                choix.addCategory(Intent.CATEGORY_OPENABLE);
                choix.setType("*/*");
                choix.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
                startActivityForResult(Intent.createChooser(choix, "Choisir un relevé"), CHOIX_FICHIER);
                return true;
            }
        });
        setContentView(page);
        page.loadUrl("https://" + adresse + "/");
    }

    private void verifier(String adresse, SslErrorHandler suite, SslError erreur) {
        final String empreinte = empreinte(erreur.getCertificate());
        if (empreinte == null || !adresse.equals(Uri.parse(erreur.getUrl()).getEncodedAuthority())) {
            suite.cancel();
            return;
        }
        String connue = reglages.getString("empreinte:" + adresse, null);
        if (connue != null) {
            if (connue.equals(empreinte)) suite.proceed();
            else {
                suite.cancel();
                changement(adresse);
            }
            return;
        }
        enAttente.add(suite);
        if (enAttente.size() > 1) return;
        String courte = empreinte.substring(0, 4) + " " + empreinte.substring(4, 8) + " " + empreinte.substring(8, 12) + " " + empreinte.substring(12, 16);
        new AlertDialog.Builder(this)
                .setTitle("Est-ce bien ton PC ?")
                .setMessage("Compare avec l'empreinte affichée sur le PC :\n\n" + courte)
                .setCancelable(false)
                .setPositiveButton("C'est la même", new DialogInterface.OnClickListener() {
                    public void onClick(DialogInterface d, int i) {
                        reglages.edit().putString("empreinte:" + adresse, empreinte).apply();
                        for (SslErrorHandler h : enAttente) h.proceed();
                        enAttente.clear();
                    }
                })
                .setNegativeButton("Non", new DialogInterface.OnClickListener() {
                    public void onClick(DialogInterface d, int i) {
                        for (SslErrorHandler h : enAttente) h.cancel();
                        enAttente.clear();
                        demanderAdresse("Connexion refusée.");
                    }
                })
                .show();
    }

    private void changement(final String adresse) {
        new AlertDialog.Builder(this)
                .setTitle("Le PC a changé")
                .setMessage("Ce n'est plus le même certificat. Continue seulement si tu as réinstallé Mes Comptes ou changé de PC.")
                .setPositiveButton("Oublier l'ancien", new DialogInterface.OnClickListener() {
                    public void onClick(DialogInterface d, int i) {
                        reglages.edit().remove("empreinte:" + adresse).apply();
                        ouvrir();
                    }
                })
                .setNegativeButton("Annuler", null)
                .show();
    }

    private static String empreinte(SslCertificate certificat) {
        try {
            byte[] brut = SslCertificate.saveState(certificat).getByteArray("x509-certificate");
            if (brut == null) return null;
            StringBuilder hexa = new StringBuilder();
            for (byte b : MessageDigest.getInstance("SHA-256").digest(brut)) hexa.append(String.format("%02X", b & 0xff));
            return hexa.toString();
        } catch (java.security.NoSuchAlgorithmException e) {
            return null;
        }
    }

    private void fermerPage() {
        if (page == null) return;
        WebView ancienne = page;
        page = null;
        ancienne.stopLoading();
        ancienne.destroy();
    }

    @Override
    protected void onActivityResult(int demande, int resultat, Intent donnees) {
        super.onActivityResult(demande, resultat, donnees);
        if (demande != CHOIX_FICHIER || fichierAttendu == null) return;
        Uri[] choisis = null;
        if (resultat == RESULT_OK && donnees != null) {
            if (donnees.getClipData() != null) {
                choisis = new Uri[donnees.getClipData().getItemCount()];
                for (int i = 0; i < choisis.length; i++) choisis[i] = donnees.getClipData().getItemAt(i).getUri();
            } else if (donnees.getData() != null) choisis = new Uri[] { donnees.getData() };
        }
        fichierAttendu.onReceiveValue(choisis);
        fichierAttendu = null;
    }

    @Override
    protected void onPause() {
        super.onPause();
        CookieManager.getInstance().flush();
    }
}

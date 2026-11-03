using UnityEngine;
using UnityEngine.SceneManagement;

public class MainMenuScript : MonoBehaviour
{
    public void OnStartClicked(){
        SceneManager.LoadScene("MedievelScene");
    }

    public void OnQuitClicked()
    {
        Application.Quit();
    }
}
